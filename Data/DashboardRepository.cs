using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using LssTraining.Web.Models;

namespace LssTraining.Web.Data;

public interface IDashboardRepository
{
    Task<DashboardMetrics> GetMetricsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ProgramSummary>> GetProgramSummariesAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ActivityItem>> GetRecentActivityAsync(int take = 8, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ParticipantRoadmap>> GetParticipantRoadmapAsync(string? search = null, CancellationToken cancellationToken = default);
    Task<EnterpriseHubOverview> GetEnterpriseOverviewAsync(CancellationToken cancellationToken = default);
}

public sealed class DashboardRepository(IDbConnectionFactory connectionFactory) : IDashboardRepository
{
    public async Task<DashboardMetrics> GetMetricsAsync(CancellationToken cancellationToken = default)
    {
        using var connection = connectionFactory.CreateConnection();
        var command = new CommandDefinition("""
            SELECT
                (SELECT COUNT(*) FROM Participants WHERE IsActive = 1) AS TotalParticipants,
                (SELECT COUNT(*) FROM Enrollments WHERE Status NOT IN ('Completed', 'Certified') AND CertifiedAt IS NULL) AS ActiveEnrollments,
                (SELECT COUNT(*) FROM Enrollments WHERE Status IN ('Completed', 'Certified') OR CertifiedAt IS NOT NULL) AS CompletedEnrollments,
                (SELECT COUNT(*) FROM GreenBeltReviews WHERE Status = 'Completed') AS GreenBeltReviewsComplete,
                (SELECT COUNT(*) FROM GreenBeltReviews) AS GreenBeltReviewsTotal;
            """, cancellationToken: cancellationToken);

        var row = await connection.QuerySingleAsync<DashboardRow>(command);
        var total = row.ActiveEnrollments + row.CompletedEnrollments;
        var completionRate = total == 0 ? 0 : Math.Round(row.CompletedEnrollments * 100m / total, 1);

        return new DashboardMetrics(
            row.TotalParticipants,
            row.ActiveEnrollments,
            row.CompletedEnrollments,
            completionRate,
            row.GreenBeltReviewsComplete,
            row.GreenBeltReviewsTotal);
    }

    public async Task<IReadOnlyList<ProgramSummary>> GetProgramSummariesAsync(CancellationToken cancellationToken = default)
    {
        using var connection = connectionFactory.CreateConnection();
        var command = new CommandDefinition("""
            SELECT p.Id,
                   p.Name,
                   p.ShortName,
                   p.Description,
                   COUNT(e.Id) AS ParticipantCount,
                   SUM(CASE WHEN e.Status IN ('Completed', 'Certified') OR e.CertifiedAt IS NOT NULL THEN 1 ELSE 0 END) AS CompletedCount,
                   SUM(CASE WHEN e.Id IS NOT NULL AND e.Status NOT IN ('Completed', 'Certified') AND e.CertifiedAt IS NULL THEN 1 ELSE 0 END) AS InProgressCount
            FROM TrainingPrograms p
            LEFT JOIN Enrollments e ON e.ProgramId = p.Id
            WHERE p.IsActive = 1
            GROUP BY p.Id, p.Name, p.ShortName, p.Description, p.SortOrder
            ORDER BY p.SortOrder;
            """, cancellationToken: cancellationToken);

        var rows = await connection.QueryAsync<ProgramRow>(command);
        return rows.Select(row =>
        {
            var rate = row.ParticipantCount == 0 ? 0 : Math.Round(row.CompletedCount * 100m / row.ParticipantCount, 1);
            var accent = row.ShortName switch
            {
                "White Belt" => "blue",
                "Yellow Belt" => "amber",
                "Green Belt" => "teal",
                _ => "navy"
            };

            return new ProgramSummary(
                row.Id,
                row.Name,
                row.ShortName,
                row.Description,
                row.ParticipantCount,
                row.CompletedCount,
                row.InProgressCount,
                rate,
                accent);
        }).ToList();
    }

    public async Task<EnterpriseHubOverview> GetEnterpriseOverviewAsync(CancellationToken cancellationToken = default)
    {
        var overview = new EnterpriseHubOverview();
        using var connection = connectionFactory.CreateConnection();

        object savingsChartPayload = new { labels = Array.Empty<string>(), actual = Array.Empty<decimal>(), forecast = Array.Empty<decimal>() };
        object wipChartPayload = new { labels = new[] { "AIS", "MLS", "OPTIC" }, trin = new double[3], trot = new double[3], hold = new double[3] };
        object energyChartPayload = new { labels = Array.Empty<string>(), values = Array.Empty<decimal>(), baseline = 0m };

        // 1. AMCI Savings Tracker Snapshot
        try
        {
            const string savSql = """
                IF OBJECT_ID('dbo.CI_SavingsProject', 'U') IS NOT NULL AND OBJECT_ID('dbo.CI_SavingsMonthly', 'U') IS NOT NULL
                BEGIN
                    DECLARE @Fy INT = ISNULL((SELECT TOP 1 FiscalYear FROM dbo.CI_SavingsProject ORDER BY LastSyncDate DESC), YEAR(GETDATE()));
                    SELECT
                        @Fy AS FiscalYear,
                        ISNULL((SELECT TOP 1 ReportMonth FROM dbo.CI_SavingsProject ORDER BY LastSyncDate DESC), '-') AS ReportMonth,
                        COUNT(1) AS TotalProjects,
                        SUM(CASE WHEN ProjectStatus = 'WIP' THEN 1 ELSE 0 END) AS WipProjects,
                        SUM(CASE WHEN ProjectStatus LIKE 'Completed%' THEN 1 ELSE 0 END) AS CompletedProjects
                    FROM dbo.CI_SavingsProject;

                    SELECT
                        CASE WHEN Department = 'Total Product Lines' OR ISNULL(Department, '') = '' THEN 'General' ELSE Department END AS Division,
                        COUNT(DISTINCT p.ProjectID) AS Projects,
                        ISNULL(SUM(CASE WHEN m.ValueType = 'ACTUAL' THEN m.AmountUsd ELSE 0 END), 0) AS ActualUsd,
                        ISNULL(SUM(CASE WHEN m.ValueType <> 'ACTUAL' THEN m.AmountUsd ELSE 0 END), 0) AS ForecastUsd
                    FROM dbo.CI_SavingsProject p
                    LEFT JOIN dbo.CI_SavingsMonthly m ON m.ProjectID = p.ProjectID
                    GROUP BY CASE WHEN Department = 'Total Product Lines' OR ISNULL(Department, '') = '' THEN 'General' ELSE Department END
                    ORDER BY (ISNULL(SUM(m.AmountUsd), 0)) DESC;

                    SELECT TOP 18
                        PeriodYear,
                        PeriodMonth,
                        SUM(CASE WHEN ValueType = 'ACTUAL' THEN AmountUsd ELSE 0 END) AS ActualUsd,
                        SUM(CASE WHEN ValueType <> 'ACTUAL' THEN AmountUsd ELSE 0 END) AS ForecastUsd
                    FROM dbo.CI_SavingsMonthly
                    GROUP BY PeriodYear, PeriodMonth
                    ORDER BY PeriodYear ASC, PeriodMonth ASC;
                END
                """;

            using var multi = await connection.QueryMultipleAsync(new CommandDefinition(savSql, cancellationToken: cancellationToken));
            if (!multi.IsConsumed)
            {
                var meta = await multi.ReadFirstOrDefaultAsync<SavingsMetaRow>();
                if (meta != null && meta.TotalProjects > 0)
                {
                    overview.SavingsFiscalYear = meta.FiscalYear;
                    overview.SavingsReportMonth = string.IsNullOrWhiteSpace(meta.ReportMonth) ? "-" : meta.ReportMonth;
                    overview.SavingsTotalProjects = meta.TotalProjects;
                    overview.SavingsWipProjects = meta.WipProjects;
                    overview.SavingsCompletedProjects = meta.CompletedProjects;

                    var divs = (await multi.ReadAsync<SavingsDivRow>()).ToList();
                    overview.SavingsByDivision = divs.Select(d => (d.Division, d.ActualUsd, d.ForecastUsd, d.Projects)).ToList();
                    overview.SavingsActualUsd = divs.Sum(d => d.ActualUsd);
                    overview.SavingsForecastUsd = divs.Sum(d => d.ForecastUsd);

                    if (divs.Count > 0)
                    {
                        overview.TopSavingsDivision = divs[0].Division;
                        overview.TopSavingsDivisionUsd = divs[0].ActualUsd + divs[0].ForecastUsd;
                    }

                    var months = (await multi.ReadAsync<SavingsMonthRow>()).ToList();
                    savingsChartPayload = new
                    {
                        labels = months.Select(m => new DateTime(m.PeriodYear, m.PeriodMonth, 1).ToString("MMM yy", CultureInfo.InvariantCulture)).ToArray(),
                        actual = months.Select(m => Math.Round(m.ActualUsd, 2)).ToArray(),
                        forecast = months.Select(m => Math.Round(m.ForecastUsd, 2)).ToArray()
                    };
                }
            }
        }
        catch { }

        // 2. Live Shopfloor WIP Snapshot
        try
        {
            const string wipSql = """
                IF OBJECT_ID('dbo.CI_LiveWIP', 'U') IS NOT NULL
                BEGIN
                    SELECT
                        ISNULL(Division, 'OTHER') AS Division,
                        COUNT(1) AS Lots,
                        ISNULL(SUM(WipQty), 0) AS TotalQty,
                        ISNULL(SUM(CASE WHEN TransStatus = 'TRIN' THEN WipQty ELSE 0 END), 0) AS TrinQty,
                        ISNULL(SUM(CASE WHEN TransStatus = 'TROT' THEN WipQty ELSE 0 END), 0) AS TrotQty,
                        ISNULL(SUM(CASE WHEN TransStatus = 'HOLD' THEN WipQty ELSE 0 END), 0) AS HoldQty,
                        MAX(LastSyncDate) AS LastSync
                    FROM dbo.CI_LiveWIP
                    GROUP BY ISNULL(Division, 'OTHER')
                    ORDER BY TotalQty DESC;
                END
                """;

            var wipRows = (await connection.QueryAsync<WipDivRow>(new CommandDefinition(wipSql, cancellationToken: cancellationToken))).ToList();
            if (wipRows.Count > 0)
            {
                overview.LiveWipTotalLots = wipRows.Sum(r => r.Lots);
                overview.LiveWipTotalQty = wipRows.Sum(r => r.TotalQty);
                overview.LiveWipTrinQty = wipRows.Sum(r => r.TrinQty);
                overview.LiveWipTrotQty = wipRows.Sum(r => r.TrotQty);
                overview.LiveWipHoldQty = wipRows.Sum(r => r.HoldQty);
                overview.LiveWipLastSync = wipRows.Max(r => r.LastSync);

                wipChartPayload = new
                {
                    labels = wipRows.Select(r => r.Division).ToArray(),
                    trin = wipRows.Select(r => Math.Round(r.TrinQty, 0)).ToArray(),
                    trot = wipRows.Select(r => Math.Round(r.TrotQty, 0)).ToArray(),
                    hold = wipRows.Select(r => Math.Round(r.HoldQty, 0)).ToArray()
                };
            }

            const string alertSql = """
                IF OBJECT_ID('dbo.CI_WipAlertHistory', 'U') IS NOT NULL
                    SELECT COUNT(1) FROM dbo.CI_WipAlertHistory WHERE AlertDate >= DATEADD(DAY, -7, CAST(GETDATE() AS DATE));
                ELSE
                    SELECT 0;
                """;
            overview.LiveWipOverMaxAlerts = await connection.ExecuteScalarAsync<int>(new CommandDefinition(alertSql, cancellationToken: cancellationToken));
        }
        catch { }

        // 3. Capacity, Workforce, Machines & Weekly Demand Snapshot
        try
        {
            const string capSql = """
                SELECT
                    CASE WHEN OBJECT_ID('dbo.CI_SQ01', 'U') IS NOT NULL THEN (SELECT COUNT(DISTINCT DeviceCode) FROM dbo.CI_SQ01) ELSE 0 END AS Sq01Devices,
                    CASE WHEN OBJECT_ID('dbo.CI_SQ01', 'U') IS NOT NULL THEN (SELECT COUNT(1) FROM dbo.CI_SQ01) ELSE 0 END AS Sq01Steps,
                    CASE WHEN OBJECT_ID('dbo.CI_Employee', 'U') IS NOT NULL THEN (SELECT COUNT(1) FROM dbo.CI_Employee) ELSE 0 END AS Employees,
                    CASE WHEN OBJECT_ID('dbo.MasterMachines', 'U') IS NOT NULL THEN (SELECT COUNT(1) FROM dbo.MasterMachines) ELSE 0 END AS Machines,
                    CASE WHEN OBJECT_ID('dbo.CI_WeeklyDemand', 'U') IS NOT NULL THEN (SELECT COUNT(DISTINCT DeviceCode) FROM dbo.CI_WeeklyDemand WHERE DemandPerWeek > 0) ELSE 0 END AS DemandSkus,
                    CASE WHEN OBJECT_ID('dbo.CI_WeeklyDemand', 'U') IS NOT NULL THEN ISNULL((
                        SELECT SUM(DemandPerWeek) FROM dbo.CI_WeeklyDemand
                        WHERE WeekCode = (SELECT MIN(WeekCode) FROM dbo.CI_WeeklyDemand WHERE DemandPerWeek > 0)
                    ), 0) ELSE 0 END AS FirstWeekDemand;
                """;

            var cap = await connection.QueryFirstOrDefaultAsync<CapSnapRow>(new CommandDefinition(capSql, cancellationToken: cancellationToken));
            if (cap != null)
            {
                overview.CapacityDevicesCount = cap.Sq01Devices;
                overview.CapacityRoutingStepsCount = cap.Sq01Steps;
                overview.ActiveEmployeesCount = cap.Employees;
                overview.TotalMachinesCount = cap.Machines;
                overview.WeeklyDemandDevicesCount = cap.DemandSkus;
                overview.CurrentWeekDemandQty = cap.FirstWeekDemand;
            }
        }
        catch { }

        // 4. Electricity & Machine Improvements Snapshot
        try
        {
            const string elcSql = """
                SELECT
                    CASE WHEN OBJECT_ID('dbo.MasterDBs', 'U') IS NOT NULL THEN (SELECT COUNT(1) FROM dbo.MasterDBs) ELSE 0 END AS DbsCount,
                    CASE WHEN OBJECT_ID('dbo.MasterMachineConnections', 'U') IS NOT NULL THEN (SELECT COUNT(DISTINCT MachCode) FROM dbo.MasterMachineConnections) ELSE 0 END AS MappedMachines,
                    CASE WHEN OBJECT_ID('dbo.MachineImprovements', 'U') IS NOT NULL THEN (SELECT COUNT(1) FROM dbo.MachineImprovements) ELSE 0 END AS ImpCount,
                    CASE WHEN OBJECT_ID('dbo.MachineImprovements', 'U') IS NOT NULL THEN ISNULL((
                        SELECT SUM(CASE WHEN BaselineKwhPerDay > ISNULL(ActualKwhPerDay, TargetKwhPerDay)
                                        THEN BaselineKwhPerDay - ISNULL(ActualKwhPerDay, TargetKwhPerDay) ELSE 0 END)
                        FROM dbo.MachineImprovements
                    ), 0) ELSE 0 END AS SavedKwh;
                """;

            var elc = await connection.QueryFirstOrDefaultAsync<ElcSnapRow>(new CommandDefinition(elcSql, cancellationToken: cancellationToken));
            if (elc != null)
            {
                overview.MonitoredDbsCount = elc.DbsCount;
                overview.MappedMachinesCount = elc.MappedMachines;
                overview.EnergyImprovementCount = elc.ImpCount;
                overview.EnergySavedKwhPerDay = Math.Round(elc.SavedKwh, 1);
            }

            const string kwhTrendSql = """
                IF OBJECT_ID('dbo.Daily_kWh_Data', 'U') IS NOT NULL
                BEGIN
                    SELECT ISNULL(AVG(DailySum), 0) AS BaselineAvg
                    FROM (
                        SELECT LogDate, SUM(Total_kWh) AS DailySum
                        FROM dbo.Daily_kWh_Data
                        WHERE LogDate >= '2026-01-01' AND LogDate <= '2026-06-30'
                        GROUP BY LogDate
                    ) b;

                    SELECT TOP 14 LogDate, SUM(Total_kWh) AS TotalKwh
                    FROM dbo.Daily_kWh_Data
                    GROUP BY LogDate
                    ORDER BY LogDate DESC;
                END
                """;

            using var kMulti = await connection.QueryMultipleAsync(new CommandDefinition(kwhTrendSql, cancellationToken: cancellationToken));
            if (!kMulti.IsConsumed)
            {
                overview.BaselineJanJun2026Kwh = Math.Round(await kMulti.ReadFirstOrDefaultAsync<decimal>(), 1);
                var recentDays = (await kMulti.ReadAsync<DailyKwhPoint>()).OrderBy(d => d.LogDate).ToList();
                if (recentDays.Count > 0)
                {
                    overview.LatestEnergyDate = recentDays[^1].LogDate;
                    overview.AvgDailyKwhRecent = Math.Round(recentDays.Average(d => d.TotalKwh), 1);
                    energyChartPayload = new
                    {
                        labels = recentDays.Select(d => d.LogDate.ToString("dd MMM", CultureInfo.InvariantCulture)).ToArray(),
                        values = recentDays.Select(d => Math.Round(d.TotalKwh, 1)).ToArray(),
                        baseline = overview.BaselineJanJun2026Kwh
                    };
                }
            }
        }
        catch { }

        overview.SpotlightChartsJson = JsonSerializer.Serialize(new
        {
            savings = savingsChartPayload,
            wip = wipChartPayload,
            energy = energyChartPayload
        });

        return overview;
    }

    public async Task<IReadOnlyList<ParticipantRoadmap>> GetParticipantRoadmapAsync(string? search = null, CancellationToken cancellationToken = default)
    {
        using var connection = connectionFactory.CreateConnection();
        var command = new CommandDefinition("""
            INSERT INTO ParticipantModules (EnrollmentId, ModuleId, ActualHours, Status, IsOverridden, UpdatedAt)
            SELECT e.Id, tm.Id, 0, 'Not Started', 0, SYSUTCDATETIME()
            FROM Enrollments e
            JOIN TrainingModules tm ON tm.ProgramId = e.ProgramId
            WHERE NOT EXISTS (
                SELECT 1
                FROM ParticipantModules pm
                WHERE pm.EnrollmentId = e.Id AND pm.ModuleId = tm.Id
            );

            WITH LatestReview AS (
                SELECT e.ParticipantId,
                       e.Id AS GreenBeltEnrollmentId,
                       r.ReviewNumber,
                       r.DmaicStage,
                       ROW_NUMBER() OVER (
                           PARTITION BY e.ParticipantId
                           ORDER BY CASE WHEN r.Status = 'In Progress' THEN 1 WHEN r.Status = 'Completed' THEN 2 ELSE 3 END,
                                    r.ReviewNumber DESC
                       ) AS rn
                FROM Enrollments e
                JOIN TrainingPrograms tp ON tp.Id = e.ProgramId
                LEFT JOIN GreenBeltReviews r ON r.EnrollmentId = e.Id
                WHERE tp.IsGreenBelt = 1
            ),
            LatestEnrollment AS (
                SELECT e.ParticipantId,
                       e.Id AS EnrollmentId,
                       e.Status AS EnrollmentStatus,
                       e.CertifiedAt,
                       tp.Name AS ProgramName,
                       (
                           SELECT COUNT(1)
                           FROM ParticipantModules pm
                           WHERE pm.EnrollmentId = e.Id
                             AND (pm.Status IN ('Completed', 'Overridden') OR pm.ActualHours >= (SELECT tm.TargetHours FROM TrainingModules tm WHERE tm.Id = pm.ModuleId))
                       ) AS CompletedModulesCount,
                       (
                           SELECT COUNT(1)
                           FROM TrainingModules tm
                           WHERE tm.ProgramId = e.ProgramId
                       ) AS TotalModulesCount,
                       ROW_NUMBER() OVER (PARTITION BY e.ParticipantId ORDER BY e.EnrolledAt DESC) AS rn
                FROM Enrollments e
                JOIN TrainingPrograms tp ON tp.Id = e.ProgramId
            )
            SELECT p.Id AS ParticipantId,
                   p.EmployeeId,
                   p.FullName,
                   p.Department,
                   COALESCE(le.ProgramName, 'Not enrolled') AS ProgramName,
                   COALESCE(p.StatusPhase, lr.DmaicStage) AS DmaicStage,
                   COALESCE(lr.ReviewNumber, 0) AS ReviewNumber,
                   CASE COALESCE(p.StatusPhase, lr.DmaicStage)
                       WHEN 'Define' THEN 0
                       WHEN 'Measure' THEN 1
                       WHEN 'Analyze' THEN 2
                       WHEN 'Improve' THEN 3
                       WHEN 'Control' THEN 4
                       ELSE -1
                   END AS StageIndex,
                   lr.GreenBeltEnrollmentId,
                   COALESCE(le.CompletedModulesCount, 0) AS CompletedModulesCount,
                   COALESCE(le.TotalModulesCount, 0) AS TotalModulesCount,
                   COALESCE(le.EnrollmentStatus, 'In Progress') AS EnrollmentStatus,
                   CASE WHEN le.EnrollmentStatus = 'Certified' OR le.CertifiedAt IS NOT NULL THEN 1 ELSE 0 END AS IsCertified
            FROM Participants p
            OUTER APPLY (SELECT TOP 1 * FROM LatestReview x WHERE x.ParticipantId = p.Id AND x.rn = 1) lr
            OUTER APPLY (SELECT TOP 1 * FROM LatestEnrollment y WHERE y.ParticipantId = p.Id AND y.rn = 1) le
            WHERE p.IsActive = 1
              AND (@Search IS NULL
                   OR p.FullName LIKE @Search
                   OR p.EmployeeId LIKE @Search
                   OR p.Department LIKE @Search
                   OR ISNULL(p.StatusPhase, '') LIKE @Search)
            ORDER BY p.FullName;

            SELECT r.*
            FROM GreenBeltReviews r
            JOIN Enrollments e ON e.Id = r.EnrollmentId
            JOIN Participants p ON p.Id = e.ParticipantId
            WHERE p.IsActive = 1
            ORDER BY r.EnrollmentId, r.ReviewNumber;
            """,
            new { Search = string.IsNullOrWhiteSpace(search) ? null : $"%{search.Trim()}%" },
            cancellationToken: cancellationToken);

        using var multi = await connection.QueryMultipleAsync(command);
        var roadmaps = (await multi.ReadAsync<ParticipantRoadmapRow>()).ToList();
        var reviewsList = (await multi.ReadAsync<GreenBeltReview>()).ToList();
        var reviewsByEnrollment = reviewsList
            .GroupBy(r => r.EnrollmentId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<GreenBeltReview>)g.ToList());

        return roadmaps.Select(r => new ParticipantRoadmap(
            r.ParticipantId,
            r.EmployeeId,
            r.FullName,
            r.Department,
            r.ProgramName,
            r.DmaicStage,
            r.ReviewNumber,
            r.StageIndex,
            r.GreenBeltEnrollmentId,
            r.GreenBeltEnrollmentId.HasValue && reviewsByEnrollment.TryGetValue(r.GreenBeltEnrollmentId.Value, out var revs) ? revs : [],
            r.CompletedModulesCount,
            r.TotalModulesCount,
            r.EnrollmentStatus,
            r.IsCertified
        )).ToList();
    }

    public async Task<IReadOnlyList<ActivityItem>> GetRecentActivityAsync(int take = 8, CancellationToken cancellationToken = default)
    {
        using var connection = connectionFactory.CreateConnection();
        var command = new CommandDefinition("""
            SELECT TOP (@Take) Description, ActorName, CreatedAt, Type
            FROM ActivityLogs
            ORDER BY CreatedAt DESC;
            """,
            new { Take = take },
            cancellationToken: cancellationToken);

        return (await connection.QueryAsync<ActivityItem>(command)).ToList();
    }

    private sealed class DashboardRow
    {
        public int TotalParticipants { get; init; }
        public int ActiveEnrollments { get; init; }
        public int CompletedEnrollments { get; init; }
        public int GreenBeltReviewsComplete { get; init; }
        public int GreenBeltReviewsTotal { get; init; }
    }

    private sealed class ProgramRow
    {
        public int Id { get; init; }
        public string Name { get; init; } = string.Empty;
        public string ShortName { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
        public int ParticipantCount { get; init; }
        public int CompletedCount { get; init; }
        public int InProgressCount { get; init; }
    }

    private sealed class ParticipantRoadmapRow
    {
        public int ParticipantId { get; init; }
        public string EmployeeId { get; init; } = string.Empty;
        public string FullName { get; init; } = string.Empty;
        public string? Department { get; init; }
        public string ProgramName { get; init; } = string.Empty;
        public string? DmaicStage { get; init; }
        public int ReviewNumber { get; init; }
        public int StageIndex { get; init; }
        public int? GreenBeltEnrollmentId { get; init; }
        public int CompletedModulesCount { get; init; }
        public int TotalModulesCount { get; init; }
        public string EnrollmentStatus { get; init; } = "In Progress";
        public bool IsCertified { get; init; }
    }

    private sealed class SavingsMetaRow
    {
        public int FiscalYear { get; init; }
        public string ReportMonth { get; init; } = "";
        public int TotalProjects { get; init; }
        public int WipProjects { get; init; }
        public int CompletedProjects { get; init; }
    }

    private sealed class SavingsDivRow
    {
        public string Division { get; init; } = "";
        public int Projects { get; init; }
        public decimal ActualUsd { get; init; }
        public decimal ForecastUsd { get; init; }
    }

    private sealed class SavingsMonthRow
    {
        public int PeriodYear { get; init; }
        public int PeriodMonth { get; init; }
        public decimal ActualUsd { get; init; }
        public decimal ForecastUsd { get; init; }
    }

    private sealed class WipDivRow
    {
        public string Division { get; init; } = "";
        public int Lots { get; init; }
        public double TotalQty { get; init; }
        public double TrinQty { get; init; }
        public double TrotQty { get; init; }
        public double HoldQty { get; init; }
        public DateTime? LastSync { get; init; }
    }

    private sealed class CapSnapRow
    {
        public int Sq01Devices { get; init; }
        public int Sq01Steps { get; init; }
        public int Employees { get; init; }
        public int Machines { get; init; }
        public int DemandSkus { get; init; }
        public decimal FirstWeekDemand { get; init; }
    }

    private sealed class ElcSnapRow
    {
        public int DbsCount { get; init; }
        public int MappedMachines { get; init; }
        public int ImpCount { get; init; }
        public decimal SavedKwh { get; init; }
    }

    private sealed class DailyKwhPoint
    {
        public DateTime LogDate { get; init; }
        public decimal TotalKwh { get; init; }
    }
}
