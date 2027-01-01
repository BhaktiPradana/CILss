using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using ClosedXML.Excel;
using Dapper;
using LssTraining.Web.Models;
using Microsoft.Data.SqlClient;

namespace LssTraining.Web.Data;

public class SavingsTrackerRepository
{
    private const int StandardRollingMonths = 12;

    private readonly IDbConnectionFactory _connectionFactory;

    private static readonly string[] DepartmentPalette =
    {
        "#2563eb", "#059669", "#d97706", "#7c3aed",
        "#e11d48", "#0891b2", "#4f46e5", "#64748b"
    };

    public SavingsTrackerRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task EnsureSchemaAsync(CancellationToken ct = default)
    {
        const string ddl = @"
IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'CI_SavingsProductLineMap' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE [dbo].[CI_SavingsProductLineMap] (
        [ProductLine]   NVARCHAR(150) NOT NULL,
        [BusinessUnit]  NVARCHAR(150) NULL,
        [Department]    NVARCHAR(150) NOT NULL,
        [LastSyncDate]  DATETIME      NOT NULL DEFAULT (GETDATE()),
        CONSTRAINT [PK_CI_SavingsProductLineMap] PRIMARY KEY CLUSTERED ([ProductLine] ASC)
    );
END;

IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'CI_SavingsProject' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE [dbo].[CI_SavingsProject] (
        [ProjectID]              NVARCHAR(50)   NOT NULL,
        [ProjectName]            NVARCHAR(300)  NOT NULL,
        [ProjectStatus]          NVARCHAR(100)  NULL,
        [SavingStatus]           NVARCHAR(100)  NULL,
        [ProjectLead]            NVARCHAR(150)  NULL,
        [ProductLine]            NVARCHAR(150)  NULL,
        [Department]             NVARCHAR(150)  NOT NULL,
        [BusinessUnit]           NVARCHAR(150)  NULL,
        [ProductivityRule]       NVARCHAR(200)  NULL,
        [SavingsType]            NVARCHAR(100)  NULL,
        [Site]                   NVARCHAR(50)   NULL,
        [SustainEta]             NVARCHAR(50)   NULL,
        [SdaisStatus]            NVARCHAR(50)   NULL,
        [InitialCommitmentMonth] DATE           NULL,
        [InitialSavingsUsd]      DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [InitialTotal12MUsd]     DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [InitialSourceFile]      NVARCHAR(300)  NULL,
        [ActualMonthsCount]      INT            NOT NULL DEFAULT (0),
        [ForecastMonthsCount]    INT            NOT NULL DEFAULT (0),
        [RunRateSavingsUsd]      DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [PlanTotalUsd]           DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [ActualPriorYearUsd]     DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [ActualYtdUsd]           DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [ForecastRemainingUsd]   DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [ForecastFutureUsd]      DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [TotalActualUsd]         DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [TotalForecastUsd]       DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [TotalSavingsUsd]        DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [FiscalYear]             INT            NOT NULL DEFAULT (2026),
        [ReportMonth]            NVARCHAR(30)   NULL,
        [SourceFile]             NVARCHAR(300)  NULL,
        [LastSyncDate]           DATETIME       NOT NULL DEFAULT (GETDATE()),
        CONSTRAINT [PK_CI_SavingsProject] PRIMARY KEY CLUSTERED ([ProjectID] ASC)
    );
END
ELSE
BEGIN
    IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.CI_SavingsProject') AND name = 'InitialCommitmentMonth')
        ALTER TABLE [dbo].[CI_SavingsProject] ADD [InitialCommitmentMonth] DATE NULL;
    IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.CI_SavingsProject') AND name = 'InitialSavingsUsd')
        ALTER TABLE [dbo].[CI_SavingsProject] ADD [InitialSavingsUsd] DECIMAL(18, 2) NOT NULL DEFAULT (0);
    IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.CI_SavingsProject') AND name = 'InitialTotal12MUsd')
        ALTER TABLE [dbo].[CI_SavingsProject] ADD [InitialTotal12MUsd] DECIMAL(18, 2) NOT NULL DEFAULT (0);
    IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.CI_SavingsProject') AND name = 'InitialSourceFile')
        ALTER TABLE [dbo].[CI_SavingsProject] ADD [InitialSourceFile] NVARCHAR(300) NULL;
    IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.CI_SavingsProject') AND name = 'ActualMonthsCount')
        ALTER TABLE [dbo].[CI_SavingsProject] ADD [ActualMonthsCount] INT NOT NULL DEFAULT (0);
    IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.CI_SavingsProject') AND name = 'ForecastMonthsCount')
        ALTER TABLE [dbo].[CI_SavingsProject] ADD [ForecastMonthsCount] INT NOT NULL DEFAULT (0);
END;

IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'CI_SavingsMonthly' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE [dbo].[CI_SavingsMonthly] (
        [ProjectID]    NVARCHAR(50)   NOT NULL,
        [PeriodDate]   DATE           NOT NULL,
        [PeriodYear]   INT            NOT NULL,
        [PeriodMonth]  INT            NOT NULL,
        [ValueType]    NVARCHAR(20)   NOT NULL,
        [AmountUsd]    DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [IsAutoRolled] BIT            NOT NULL DEFAULT (0),
        [LastSyncDate] DATETIME       NOT NULL DEFAULT (GETDATE()),
        CONSTRAINT [PK_CI_SavingsMonthly] PRIMARY KEY CLUSTERED ([ProjectID] ASC, [PeriodDate] ASC)
    );
END
ELSE
BEGIN
    IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.CI_SavingsMonthly') AND name = 'IsAutoRolled')
        ALTER TABLE [dbo].[CI_SavingsMonthly] ADD [IsAutoRolled] BIT NOT NULL DEFAULT (0);
END;";

        using var conn = _connectionFactory.CreateConnection();
        await conn.ExecuteAsync(new CommandDefinition(ddl, cancellationToken: ct));
    }

    public async Task<SavingsTrackerDashboardResult> GetDashboardAsync(SavingsTrackerFilter filter, CancellationToken ct = default)
    {
        var result = new SavingsTrackerDashboardResult();

        try
        {
            await EnsureSchemaAsync(ct);

            using var conn = _connectionFactory.CreateConnection();

            var allProjects = (await conn.QueryAsync<SavingsProjectRow>(
                new CommandDefinition("SELECT * FROM [dbo].[CI_SavingsProject] ORDER BY TotalSavingsUsd DESC, ProjectID ASC", cancellationToken: ct))).ToList();

            var refMapRows = (await conn.QueryAsync<(string ProductLine, string Department)>(
                new CommandDefinition("SELECT ProductLine, Department FROM [dbo].[CI_SavingsProductLineMap] ORDER BY Department ASC, ProductLine ASC", cancellationToken: ct))).ToList();

            var allMonthly = (await conn.QueryAsync<SavingsMonthlyPoint>(
                new CommandDefinition(@"
                    SELECT m.ProjectID, p.Department, m.PeriodDate, m.PeriodYear, m.PeriodMonth, m.ValueType, m.AmountUsd, m.IsAutoRolled
                    FROM [dbo].[CI_SavingsMonthly] m
                    INNER JOIN [dbo].[CI_SavingsProject] p ON p.ProjectID = m.ProjectID
                    ORDER BY m.PeriodDate ASC", cancellationToken: ct))).ToList();

            if (allProjects.Count == 0)
            {
                result.HasData = false;
                result.SelectedYear = filter.Year ?? DateTime.Today.Year;
                return result;
            }

            result.HasData = true;
            result.LastSyncDate = allProjects.Max(p => p.LastSyncDate);
            var latestMeta = allProjects.OrderByDescending(p => p.LastSyncDate).First();
            result.ReportMonth = string.IsNullOrWhiteSpace(latestMeta.ReportMonth) ? "-" : latestMeta.ReportMonth;
            result.SourceFile = string.IsNullOrWhiteSpace(latestMeta.SourceFile) ? "-" : latestMeta.SourceFile;

            result.AvailableYears = allMonthly.Select(m => m.PeriodYear).Distinct().OrderBy(y => y).ToList();
            if (result.AvailableYears.Count == 0)
                result.AvailableYears.Add(latestMeta.FiscalYear > 0 ? latestMeta.FiscalYear : DateTime.Today.Year);

            int selectedYear = filter.Year ?? (result.AvailableYears.Contains(latestMeta.FiscalYear) ? latestMeta.FiscalYear : result.AvailableYears[0]);
            result.SelectedYear = selectedYear;

            // Build strict Division (Department) -> Product Line hierarchy from Reference Table + active projects
            var plByDept = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var rm in refMapRows)
            {
                string deptName = NormalizeDivisionName(rm.Department, rm.ProductLine);
                if (string.IsNullOrWhiteSpace(deptName) || string.IsNullOrWhiteSpace(rm.ProductLine)) continue;
                if (!plByDept.TryGetValue(deptName, out var set))
                {
                    set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    plByDept[deptName] = set;
                }
                set.Add(rm.ProductLine.Trim());
            }

            foreach (var proj in allProjects)
            {
                proj.Department = NormalizeDivisionName(proj.Department, proj.ProductLine);
                if (!string.IsNullOrWhiteSpace(proj.Department) && !string.IsNullOrWhiteSpace(proj.ProductLine))
                {
                    if (!plByDept.TryGetValue(proj.Department, out var set))
                    {
                        set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        plByDept[proj.Department] = set;
                    }
                    set.Add(proj.ProductLine.Trim());
                }
            }

            foreach (var m in allMonthly)
                m.Department = NormalizeDivisionName(m.Department, null);

            result.ProductLinesByDepartment = plByDept
                .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(
                    kv => kv.Key,
                    kv => kv.Value.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList(),
                    StringComparer.OrdinalIgnoreCase);

            result.AvailableDepartments = result.ProductLinesByDepartment.Keys
                .Union(allProjects.Select(p => p.Department).Where(x => !string.IsNullOrWhiteSpace(x)), StringComparer.OrdinalIgnoreCase)
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                .ToList();

            // Cascade Product Line options strictly by selected Division (Department)
            if (!string.IsNullOrWhiteSpace(filter.Department) &&
                result.ProductLinesByDepartment.TryGetValue(filter.Department, out var deptProductLines))
            {
                result.AvailableProductLines = deptProductLines;
                if (!string.IsNullOrWhiteSpace(filter.ProductLine) &&
                    !deptProductLines.Contains(filter.ProductLine, StringComparer.OrdinalIgnoreCase))
                {
                    filter.ProductLine = null;
                }
            }
            else
            {
                result.AvailableProductLines = result.ProductLinesByDepartment.Values
                    .SelectMany(x => x)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }

            result.EffectiveProductLine = filter.ProductLine;
            result.AvailableProjectStatuses = allProjects.Select(p => p.ProjectStatus).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();
            result.AvailableSavingStatuses = allProjects.Select(p => p.SavingStatus).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();
            result.AvailableProductivityRules = allProjects.Select(p => p.ProductivityRule).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();

            IEnumerable<SavingsProjectRow> filtered = allProjects;
            if (!string.IsNullOrWhiteSpace(filter.Department))
                filtered = filtered.Where(p => string.Equals(p.Department, filter.Department, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(filter.ProductLine))
                filtered = filtered.Where(p => string.Equals(p.ProductLine, filter.ProductLine, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(filter.ProjectStatus))
                filtered = filtered.Where(p => string.Equals(p.ProjectStatus, filter.ProjectStatus, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(filter.SavingStatus))
                filtered = filtered.Where(p => string.Equals(p.SavingStatus, filter.SavingStatus, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(filter.ProductivityRule))
                filtered = filtered.Where(p => string.Equals(p.ProductivityRule, filter.ProductivityRule, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(filter.SearchTerm))
            {
                string q = filter.SearchTerm.Trim();
                filtered = filtered.Where(p =>
                    p.ProjectID.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    p.ProjectName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    p.ProjectLead.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    p.ProductLine.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    p.Department.Contains(q, StringComparison.OrdinalIgnoreCase));
            }

            var filteredProjects = filtered.ToList();
            var filteredProjectIds = new HashSet<string>(filteredProjects.Select(p => p.ProjectID), StringComparer.OrdinalIgnoreCase);

            var filteredMonthly = allMonthly
                .Where(m => filteredProjectIds.Contains(m.ProjectID) && (selectedYear == 0 || m.PeriodYear == selectedYear))
                .ToList();

            var monthlyByProjectSelected = filteredMonthly
                .GroupBy(m => m.ProjectID, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

            var monthlyByProjectAllYears = allMonthly
                .Where(m => filteredProjectIds.Contains(m.ProjectID))
                .GroupBy(m => m.ProjectID, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

            foreach (var p in filteredProjects)
            {
                if (monthlyByProjectSelected.TryGetValue(p.ProjectID, out var pMonths))
                {
                    p.SelectedActualUsd = pMonths.Where(m => string.Equals(m.ValueType, "ACTUAL", StringComparison.OrdinalIgnoreCase)).Sum(m => m.AmountUsd);
                    p.SelectedForecastUsd = pMonths.Where(m => !string.Equals(m.ValueType, "ACTUAL", StringComparison.OrdinalIgnoreCase)).Sum(m => m.AmountUsd);
                }
                else
                {
                    p.SelectedActualUsd = 0m;
                    p.SelectedForecastUsd = 0m;
                }
            }

            result.Projects = filteredProjects
                .OrderByDescending(p => p.SelectedTotalUsd)
                .ThenByDescending(p => p.TotalSavingsUsd)
                .ThenBy(p => p.ProjectID)
                .ToList();

            result.TotalProjects = filteredProjects.Count;
            result.CompletedProjects = filteredProjects.Count(p => p.ProjectStatus.Contains("Completed", StringComparison.OrdinalIgnoreCase));
            result.WipProjects = filteredProjects.Count(p => string.Equals(p.ProjectStatus, "WIP", StringComparison.OrdinalIgnoreCase));
            result.CanceledProjects = filteredProjects.Count(p => p.ProjectStatus.Contains("Cancel", StringComparison.OrdinalIgnoreCase));
            result.TotalActualUsd = filteredProjects.Sum(p => p.SelectedActualUsd);
            result.TotalForecastUsd = filteredProjects.Sum(p => p.SelectedForecastUsd);
            result.TotalPlanUsd = filteredProjects.Sum(p => p.PlanTotalUsd);
            result.TotalRunRateUsd = filteredProjects.Sum(p => p.RunRateSavingsUsd);

            decimal grandTotalPositive = Math.Max(1m, filteredProjects.Sum(p => Math.Max(0m, p.SelectedTotalUsd)));
            result.DepartmentSummaries = filteredProjects
                .GroupBy(p => p.Department, StringComparer.OrdinalIgnoreCase)
                .Select(g => new DepartmentSavingsSummary
                {
                    Department = g.Key,
                    ProjectCount = g.Count(),
                    ActiveProjects = g.Count(x => string.Equals(x.ProjectStatus, "WIP", StringComparison.OrdinalIgnoreCase)),
                    CompletedProjects = g.Count(x => x.ProjectStatus.Contains("Completed", StringComparison.OrdinalIgnoreCase)),
                    ActualUsd = g.Sum(x => x.SelectedActualUsd),
                    ForecastUsd = g.Sum(x => x.SelectedForecastUsd),
                    SharePercent = Math.Round((Math.Max(0m, g.Sum(x => x.SelectedTotalUsd)) / grandTotalPositive) * 100m, 1)
                })
                .OrderByDescending(d => d.TotalUsd)
                .ToList();

            if (result.DepartmentSummaries.Count > 0)
            {
                result.TopDepartmentName = result.DepartmentSummaries[0].Department;
                result.TopDepartmentUsd = result.DepartmentSummaries[0].TotalUsd;
            }

            List<DateTime> periods;
            if (selectedYear > 0)
            {
                periods = Enumerable.Range(1, 12).Select(m => new DateTime(selectedYear, m, 1)).ToList();
            }
            else
            {
                periods = filteredMonthly.Select(m => new DateTime(m.PeriodYear, m.PeriodMonth, 1)).Distinct().OrderBy(d => d).ToList();
                if (periods.Count == 0)
                    periods = Enumerable.Range(1, 12).Select(m => new DateTime(DateTime.Today.Year, m, 1)).ToList();
            }

            var periodLabels = periods.Select(d => selectedYear > 0 ? d.ToString("MMM yyyy", CultureInfo.InvariantCulture) : d.ToString("MMM yy", CultureInfo.InvariantCulture)).ToList();
            var periodTypes = periods.Select(d =>
            {
                var pts = filteredMonthly.Where(m => m.PeriodYear == d.Year && m.PeriodMonth == d.Month).ToList();
                if (pts.Count == 0) return "NONE";
                return pts.Any(x => string.Equals(x.ValueType, "ACTUAL", StringComparison.OrdinalIgnoreCase)) ? "ACTUAL" : "FCST";
            }).ToList();

            var depts = result.DepartmentSummaries.Select(d => d.Department).ToList();
            var deptDatasets = new List<object>();
            for (int i = 0; i < depts.Count; i++)
            {
                string dept = depts[i];
                string color = DepartmentPalette[i % DepartmentPalette.Length];
                var monthlyVals = new List<decimal>();
                var cumulativeVals = new List<decimal>();
                decimal running = 0m;

                foreach (var d in periods)
                {
                    decimal val = filteredMonthly
                        .Where(m => string.Equals(m.Department, dept, StringComparison.OrdinalIgnoreCase) && m.PeriodYear == d.Year && m.PeriodMonth == d.Month)
                        .Sum(m => m.AmountUsd);
                    val = Math.Round(val, 2);
                    running += val;
                    monthlyVals.Add(val);
                    cumulativeVals.Add(Math.Round(running, 2));
                }

                deptDatasets.Add(new { label = dept, color, monthly = monthlyVals, cumulative = cumulativeVals });
            }

            result.TrendChartJson = JsonSerializer.Serialize(new { labels = periodLabels, periodTypes, departments = deptDatasets });

            var actualMonthly = new List<decimal>();
            var fcstMonthly = new List<decimal>();
            var totalCumulative = new List<decimal>();
            decimal cumTotal = 0m;
            foreach (var d in periods)
            {
                decimal act = Math.Round(filteredMonthly.Where(m => m.PeriodYear == d.Year && m.PeriodMonth == d.Month && string.Equals(m.ValueType, "ACTUAL", StringComparison.OrdinalIgnoreCase)).Sum(m => m.AmountUsd), 2);
                decimal fcst = Math.Round(filteredMonthly.Where(m => m.PeriodYear == d.Year && m.PeriodMonth == d.Month && !string.Equals(m.ValueType, "ACTUAL", StringComparison.OrdinalIgnoreCase)).Sum(m => m.AmountUsd), 2);
                cumTotal += act + fcst;
                actualMonthly.Add(act);
                fcstMonthly.Add(fcst);
                totalCumulative.Add(Math.Round(cumTotal, 2));
            }

            result.ActualVsFcstChartJson = JsonSerializer.Serialize(new { labels = periodLabels, actual = actualMonthly, forecast = fcstMonthly, cumulative = totalCumulative });

            result.DepartmentShareJson = JsonSerializer.Serialize(new
            {
                labels = result.DepartmentSummaries.Select(d => d.Department).ToList(),
                actual = result.DepartmentSummaries.Select(d => Math.Round(d.ActualUsd, 2)).ToList(),
                forecast = result.DepartmentSummaries.Select(d => Math.Round(d.ForecastUsd, 2)).ToList(),
                colors = result.DepartmentSummaries.Select((_, idx) => DepartmentPalette[idx % DepartmentPalette.Length]).ToList()
            });

            // Per-project full 12-month Actual + Rolling Forecast breakdown for Modal
            var projMonthlyPayload = new Dictionary<string, object>();
            foreach (var p in result.Projects)
            {
                if (!monthlyByProjectAllYears.TryGetValue(p.ProjectID, out var pts))
                    pts = new List<SavingsMonthlyPoint>();

                projMonthlyPayload[p.ProjectID] = new
                {
                    projectId = p.ProjectID,
                    projectName = p.ProjectName,
                    department = p.Department,
                    productLine = p.ProductLine,
                    businessUnit = p.BusinessUnit,
                    projectLead = p.ProjectLead,
                    projectStatus = p.ProjectStatus,
                    savingStatus = p.SavingStatus,
                    productivityRule = p.ProductivityRule,
                    savingsType = p.SavingsType,
                    sustainEta = p.SustainEta,
                    sdaisStatus = p.SdaisStatus,
                    initialCommitmentMonth = p.InitialCommitmentLabel,
                    initialSavingsUsd = p.InitialSavingsUsd,
                    initialTotal12MUsd = p.InitialTotal12MUsd,
                    initialSourceFile = p.InitialSourceFile,
                    actualMonthsCount = p.ActualMonthsCount,
                    forecastMonthsCount = p.ForecastMonthsCount,
                    runRateUsd = p.RunRateSavingsUsd,
                    planUsd = p.PlanTotalUsd,
                    actualUsd = p.TotalActualUsd,
                    forecastUsd = p.TotalForecastUsd,
                    months = pts.OrderBy(x => x.PeriodDate).Select(x => new
                    {
                        label = x.PeriodDate.ToString("MMM yyyy", CultureInfo.InvariantCulture),
                        type = x.ValueType,
                        amount = Math.Round(x.AmountUsd, 2),
                        rolled = x.IsAutoRolled
                    }).ToList()
                };
            }
            result.ProjectMonthlyMapJson = JsonSerializer.Serialize(projMonthlyPayload);
        }
        catch (Exception ex)
        {
            result.HasDatabaseError = true;
            result.ErrorMessage = ex.Message;
        }

        return result;
    }

    // Flexible direct Excel upload/import with immutable Initial Savings lock & 12-month rolling forecast
    public async Task<SavingsImportSummary> ImportFromExcelStreamAsync(Stream excelStream, string sourceFileName, CancellationToken ct = default)
    {
        var summary = new SavingsImportSummary();
        try
        {
            await EnsureSchemaAsync(ct);

            using var wb = new XLWorkbook(excelStream);
            var wsProjects = wb.Worksheets.FirstOrDefault(w => w.Name.Equals("Projects", StringComparison.OrdinalIgnoreCase))
                ?? wb.Worksheets.FirstOrDefault(w => w.Name.Contains("Project", StringComparison.OrdinalIgnoreCase));

            if (wsProjects == null)
                return new SavingsImportSummary { Success = false, Message = "Sheet 'Projects' tidak ditemukan pada file Excel." };

            var wsRef = wb.Worksheets.FirstOrDefault(w => w.Name.Equals("Reference Table", StringComparison.OrdinalIgnoreCase))
                ?? wb.Worksheets.FirstOrDefault(w => w.Name.Contains("Reference", StringComparison.OrdinalIgnoreCase));

            var refMappings = new Dictionary<string, (string ProductLine, string Bu, string Dept)>(StringComparer.OrdinalIgnoreCase);
            var buToDept = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            if (wsRef != null)
            {
                int refMaxCol = wsRef.LastColumnUsed()?.ColumnNumber() ?? 15;
                int refMaxRow = wsRef.LastRowUsed()?.RowNumber() ?? 1;
                int colPl = 7, colBu = 8, colDiv = 9;
                for (int c = 1; c <= refMaxCol; c++)
                {
                    string h = wsRef.Cell(1, c).GetString().Trim();
                    if (h.Equals("Product Line", StringComparison.OrdinalIgnoreCase)) colPl = c;
                    else if (h.StartsWith("BU", StringComparison.OrdinalIgnoreCase)) colBu = c;
                    else if (h.Equals("Division", StringComparison.OrdinalIgnoreCase)) colDiv = c;
                }

                for (int r = 2; r <= refMaxRow; r++)
                {
                    string pl = wsRef.Cell(r, colPl).GetString().Trim();
                    if (string.IsNullOrWhiteSpace(pl)) continue;
                    string bu = wsRef.Cell(r, colBu).GetString().Trim();
                    string div = wsRef.Cell(r, colDiv).GetString().Trim();
                    string dept = NormalizeDivisionName(!string.IsNullOrWhiteSpace(div) ? div : bu, pl);

                    refMappings[pl] = (pl, bu, dept);
                    if (!string.IsNullOrWhiteSpace(bu) && !string.IsNullOrWhiteSpace(div) && !buToDept.ContainsKey(bu))
                        buToDept[bu] = div;
                }
            }

            string titleCell = wsProjects.Cell(1, 3).GetString().Trim();
            string reportMonth = wsProjects.Cell(2, 3).GetString().Trim();
            int fiscalYear = DetectFiscalYear(titleCell, sourceFileName);

            int headerRow = 5;
            int maxRow = wsProjects.LastRowUsed()?.RowNumber() ?? 5;
            int maxCol = wsProjects.LastColumnUsed()?.ColumnNumber() ?? 72;

            for (int r = 1; r <= Math.Min(12, maxRow); r++)
            {
                for (int c = 1; c <= Math.Min(15, maxCol); c++)
                {
                    if (wsProjects.Cell(r, c).GetString().Contains("Project ID", StringComparison.OrdinalIgnoreCase))
                    {
                        headerRow = r;
                        break;
                    }
                }
            }

            int typeRow = Math.Max(1, headerRow - 1);
            int colProjectId = FindCol(wsProjects, headerRow, maxCol, "Project ID", 3);
            int colSite = FindCol(wsProjects, headerRow, maxCol, "Site", 5, preferExact: true);
            int colProjectName = FindCol(wsProjects, headerRow, maxCol, "Project Name", 6);
            int colProjectStatus = FindCol(wsProjects, headerRow, maxCol, "Project Status", 7);
            int colSavingStatus = FindCol(wsProjects, headerRow, maxCol, "Saving Status", 8);
            int colProjectLead = FindCol(wsProjects, headerRow, maxCol, "Project Lead", 9);
            int colProductLine = FindCol(wsProjects, headerRow, maxCol, "Product Line", 11);
            int colBuRef = FindCol(wsProjects, headerRow, maxCol, "BU (reference)", 12);
            int colProdRule = FindCol(wsProjects, headerRow, maxCol, "Productivity Rule", 13);
            int colSavingsType = FindCol(wsProjects, headerRow, maxCol, "Savings Type", 14);
            int colSustainEta = FindCol(wsProjects, headerRow, maxCol, "Sustain/ Complete ETA", 17);
            int colSdais = FindCol(wsProjects, headerRow, maxCol, "SDAIS", 18);
            int colRunRate = FindCol(wsProjects, headerRow, maxCol, "Run-rate Savings", 25);
            int colPlanTotal = FindCol(wsProjects, headerRow, maxCol, "FY26 TOTAL", 32);
            if (colPlanTotal == 32 && !wsProjects.Cell(headerRow, 32).GetString().Contains("TOTAL", StringComparison.OrdinalIgnoreCase))
                colPlanTotal = FindCol(wsProjects, headerRow, maxCol, "TOTAL", 32);
            int colActualPrior = FindCol(wsProjects, headerRow, maxCol, "Actualized Prior Year", 34);

            var monthCols = new List<(int Col, DateTime PeriodDate, string ValueType)>();
            for (int c = 1; c <= maxCol; c++)
            {
                var cell = wsProjects.Cell(headerRow, c);
                DateTime periodDate;
                if (cell.DataType == XLDataType.DateTime)
                    periodDate = cell.GetDateTime();
                else if (!DateTime.TryParse(cell.GetString().Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out periodDate))
                    continue;

                if (periodDate.Year < 2020 || periodDate.Year > 2040) continue;

                string rawType = wsProjects.Cell(typeRow, c).GetString().Trim().ToUpperInvariant();
                string valueType = rawType.Contains("ACTUAL") ? "ACTUAL" : "FCST";
                monthCols.Add((c, new DateTime(periodDate.Year, periodDate.Month, 1), valueType));
            }
            monthCols = monthCols.OrderBy(x => x.PeriodDate).ToList();

            if (fiscalYear == 0 && monthCols.Count > 0)
                fiscalYear = monthCols.Min(x => x.PeriodDate.Year);
            if (fiscalYear == 0)
                fiscalYear = DateTime.Today.Year;

            string safeSourceFile = Truncate(Path.GetFileName(sourceFileName), 300);

            var projects = new List<SavingsProjectRow>();
            var monthlyRows = new List<SavingsMonthlyPoint>();
            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int r = headerRow + 1; r <= maxRow; r++)
            {
                string pid = wsProjects.Cell(r, colProjectId).GetString().Trim();
                string pname = wsProjects.Cell(r, colProjectName).GetString().Trim();

                if (pname.StartsWith("Total", StringComparison.OrdinalIgnoreCase) ||
                    pid.StartsWith("X-MAP", StringComparison.OrdinalIgnoreCase))
                    break;

                if (string.IsNullOrWhiteSpace(pid) || string.IsNullOrWhiteSpace(pname)) continue;
                if (!seenIds.Add(pid)) continue;

                string pStatus = Truncate(wsProjects.Cell(r, colProjectStatus).GetString().Trim(), 100);
                string sStatus = Truncate(wsProjects.Cell(r, colSavingStatus).GetString().Trim(), 100);
                string pl = wsProjects.Cell(r, colProductLine).GetString().Trim();
                string bu = wsProjects.Cell(r, colBuRef).GetString().Trim();
                string dept = ResolveDepartment(pl, bu, refMappings, buToDept);
                decimal runRate = Math.Round(TryGetDecimal(wsProjects.Cell(r, colRunRate)), 2);

                // Extract raw non-zero ACTUAL & FCST months
                var rawActuals = new List<SavingsMonthlyPoint>();
                var rawFcsts = new List<SavingsMonthlyPoint>();

                foreach (var mc in monthCols)
                {
                    decimal amt = Math.Round(TryGetDecimal(wsProjects.Cell(r, mc.Col)), 2);
                    if (amt == 0m) continue;

                    var pt = new SavingsMonthlyPoint
                    {
                        ProjectID = Truncate(pid, 50),
                        Department = Truncate(dept, 150),
                        PeriodDate = mc.PeriodDate,
                        PeriodYear = mc.PeriodDate.Year,
                        PeriodMonth = mc.PeriodDate.Month,
                        ValueType = mc.ValueType,
                        AmountUsd = amt,
                        IsAutoRolled = false
                    };

                    if (mc.ValueType == "ACTUAL") rawActuals.Add(pt);
                    else rawFcsts.Add(pt);
                }

                // Apply 12-month rolling forecast rule: Actual non-zero months + Forecast months = 12M
                var normalizedMonths = NormalizeRolling12Months(rawActuals, rawFcsts, pStatus, sStatus, runRate);
                monthlyRows.AddRange(normalizedMonths);

                // Initial commitment candidate (only locked if ProjectID has no existing InitialCommitmentMonth in DB)
                var firstNonZero = normalizedMonths.OrderBy(m => m.PeriodDate).FirstOrDefault();
                DateTime? initMonth = firstNonZero?.PeriodDate;
                decimal initUsd = firstNonZero?.AmountUsd ?? 0m;
                decimal initTotal12M = Math.Round(normalizedMonths.Sum(m => m.AmountUsd), 2);

                decimal actualYtd = normalizedMonths.Where(m => m.ValueType == "ACTUAL" && m.PeriodYear == fiscalYear).Sum(m => m.AmountUsd);
                decimal fcstRem = normalizedMonths.Where(m => m.ValueType != "ACTUAL" && m.PeriodYear == fiscalYear).Sum(m => m.AmountUsd);
                decimal fcstFuture = normalizedMonths.Where(m => m.ValueType != "ACTUAL" && m.PeriodYear > fiscalYear).Sum(m => m.AmountUsd);
                decimal totalActual = normalizedMonths.Where(m => m.ValueType == "ACTUAL").Sum(m => m.AmountUsd);
                decimal totalFcst = normalizedMonths.Where(m => m.ValueType != "ACTUAL").Sum(m => m.AmountUsd);
                decimal actualPrior = Math.Round(TryGetDecimal(wsProjects.Cell(r, colActualPrior)), 2);

                projects.Add(new SavingsProjectRow
                {
                    ProjectID = Truncate(pid, 50),
                    ProjectName = Truncate(pname, 300),
                    ProjectStatus = pStatus,
                    SavingStatus = sStatus,
                    ProjectLead = Truncate(wsProjects.Cell(r, colProjectLead).GetString().Trim(), 150),
                    ProductLine = Truncate(pl, 150),
                    Department = Truncate(dept, 150),
                    BusinessUnit = Truncate(bu, 150),
                    ProductivityRule = Truncate(wsProjects.Cell(r, colProdRule).GetString().Trim(), 200),
                    SavingsType = Truncate(wsProjects.Cell(r, colSavingsType).GetString().Trim(), 100),
                    Site = Truncate(wsProjects.Cell(r, colSite).GetString().Trim(), 50),
                    SustainEta = Truncate(wsProjects.Cell(r, colSustainEta).GetString().Trim(), 50),
                    SdaisStatus = Truncate(wsProjects.Cell(r, colSdais).GetString().Trim(), 50),
                    InitialCommitmentMonth = initMonth,
                    InitialSavingsUsd = initUsd,
                    InitialTotal12MUsd = initTotal12M,
                    InitialSourceFile = initMonth.HasValue ? safeSourceFile : string.Empty,
                    ActualMonthsCount = normalizedMonths.Count(m => m.ValueType == "ACTUAL"),
                    ForecastMonthsCount = normalizedMonths.Count(m => m.ValueType != "ACTUAL"),
                    RunRateSavingsUsd = runRate,
                    PlanTotalUsd = Math.Round(TryGetDecimal(wsProjects.Cell(r, colPlanTotal)), 2),
                    ActualPriorYearUsd = actualPrior,
                    ActualYtdUsd = Math.Round(actualYtd, 2),
                    ForecastRemainingUsd = Math.Round(fcstRem, 2),
                    ForecastFutureUsd = Math.Round(fcstFuture, 2),
                    TotalActualUsd = Math.Round(totalActual, 2),
                    TotalForecastUsd = Math.Round(totalFcst, 2),
                    TotalSavingsUsd = Math.Round(actualPrior + totalActual + totalFcst, 2),
                    FiscalYear = fiscalYear,
                    ReportMonth = Truncate(reportMonth, 30),
                    SourceFile = safeSourceFile
                });
            }

            using var conn = (SqlConnection)_connectionFactory.CreateConnection();
            await conn.OpenAsync(ct);
            using var tx = conn.BeginTransaction();
            try
            {
                foreach (var kv in refMappings.Values)
                {
                    await conn.ExecuteAsync(@"
                        MERGE [dbo].[CI_SavingsProductLineMap] AS t
                        USING (SELECT @ProductLine AS ProductLine, @BusinessUnit AS BusinessUnit, @Department AS Department) AS s
                        ON t.ProductLine = s.ProductLine
                        WHEN MATCHED THEN UPDATE SET BusinessUnit = s.BusinessUnit, Department = s.Department, LastSyncDate = GETDATE()
                        WHEN NOT MATCHED THEN INSERT (ProductLine, BusinessUnit, Department, LastSyncDate)
                            VALUES (s.ProductLine, s.BusinessUnit, s.Department, GETDATE());",
                        new { ProductLine = Truncate(kv.ProductLine, 150), BusinessUnit = Truncate(kv.Bu, 150), Department = Truncate(kv.Dept, 150) }, tx);
                }

                // MERGE CI_SavingsProject: preserves existing locked InitialCommitmentMonth & InitialSavingsUsd forever!
                foreach (var p in projects)
                {
                    await conn.ExecuteAsync(@"
                        MERGE [dbo].[CI_SavingsProject] AS t
                        USING (SELECT @ProjectID AS ProjectID) AS s
                        ON t.ProjectID = s.ProjectID
                        WHEN MATCHED THEN
                            UPDATE SET
                                ProjectName            = @ProjectName,
                                ProjectStatus          = @ProjectStatus,
                                SavingStatus           = @SavingStatus,
                                ProjectLead            = @ProjectLead,
                                ProductLine            = @ProductLine,
                                Department             = @Department,
                                BusinessUnit           = @BusinessUnit,
                                ProductivityRule       = @ProductivityRule,
                                SavingsType            = @SavingsType,
                                Site                   = @Site,
                                SustainEta             = @SustainEta,
                                SdaisStatus            = @SdaisStatus,
                                InitialCommitmentMonth = CASE WHEN t.InitialCommitmentMonth IS NOT NULL THEN t.InitialCommitmentMonth ELSE @InitialCommitmentMonth END,
                                InitialSavingsUsd      = CASE WHEN t.InitialCommitmentMonth IS NOT NULL THEN t.InitialSavingsUsd ELSE @InitialSavingsUsd END,
                                InitialTotal12MUsd     = CASE WHEN t.InitialCommitmentMonth IS NOT NULL THEN t.InitialTotal12MUsd ELSE @InitialTotal12MUsd END,
                                InitialSourceFile      = CASE WHEN t.InitialCommitmentMonth IS NOT NULL THEN t.InitialSourceFile ELSE @InitialSourceFile END,
                                ActualMonthsCount      = @ActualMonthsCount,
                                ForecastMonthsCount    = @ForecastMonthsCount,
                                RunRateSavingsUsd      = @RunRateSavingsUsd,
                                PlanTotalUsd           = @PlanTotalUsd,
                                ActualPriorYearUsd     = @ActualPriorYearUsd,
                                ActualYtdUsd           = @ActualYtdUsd,
                                ForecastRemainingUsd   = @ForecastRemainingUsd,
                                ForecastFutureUsd      = @ForecastFutureUsd,
                                TotalActualUsd         = @TotalActualUsd,
                                TotalForecastUsd       = @TotalForecastUsd,
                                TotalSavingsUsd        = @TotalSavingsUsd,
                                FiscalYear             = @FiscalYear,
                                ReportMonth            = @ReportMonth,
                                SourceFile             = @SourceFile,
                                LastSyncDate           = GETDATE()
                        WHEN NOT MATCHED THEN
                            INSERT (ProjectID, ProjectName, ProjectStatus, SavingStatus, ProjectLead, ProductLine, Department, BusinessUnit,
                                    ProductivityRule, SavingsType, Site, SustainEta, SdaisStatus,
                                    InitialCommitmentMonth, InitialSavingsUsd, InitialTotal12MUsd, InitialSourceFile,
                                    ActualMonthsCount, ForecastMonthsCount,
                                    RunRateSavingsUsd, PlanTotalUsd, ActualPriorYearUsd, ActualYtdUsd, ForecastRemainingUsd, ForecastFutureUsd,
                                    TotalActualUsd, TotalForecastUsd, TotalSavingsUsd, FiscalYear, ReportMonth, SourceFile, LastSyncDate)
                            VALUES (@ProjectID, @ProjectName, @ProjectStatus, @SavingStatus, @ProjectLead, @ProductLine, @Department, @BusinessUnit,
                                    @ProductivityRule, @SavingsType, @Site, @SustainEta, @SdaisStatus,
                                    @InitialCommitmentMonth, @InitialSavingsUsd, @InitialTotal12MUsd, @InitialSourceFile,
                                    @ActualMonthsCount, @ForecastMonthsCount,
                                    @RunRateSavingsUsd, @PlanTotalUsd, @ActualPriorYearUsd, @ActualYtdUsd, @ForecastRemainingUsd, @ForecastFutureUsd,
                                    @TotalActualUsd, @TotalForecastUsd, @TotalSavingsUsd, @FiscalYear, @ReportMonth, @SourceFile, GETDATE());",
                        p, tx);
                }

                // Refresh monthly Actual + 12M Rolling Forecast rows cleanly
                await conn.ExecuteAsync("DELETE FROM [dbo].[CI_SavingsMonthly]", transaction: tx);

                if (monthlyRows.Count > 0)
                {
                    var dt = new DataTable();
                    dt.Columns.Add("ProjectID", typeof(string));
                    dt.Columns.Add("PeriodDate", typeof(DateTime));
                    dt.Columns.Add("PeriodYear", typeof(int));
                    dt.Columns.Add("PeriodMonth", typeof(int));
                    dt.Columns.Add("ValueType", typeof(string));
                    dt.Columns.Add("AmountUsd", typeof(decimal));
                    dt.Columns.Add("IsAutoRolled", typeof(bool));

                    foreach (var m in monthlyRows)
                        dt.Rows.Add(m.ProjectID, m.PeriodDate, m.PeriodYear, m.PeriodMonth, m.ValueType, m.AmountUsd, m.IsAutoRolled);

                    using var bulk = new SqlBulkCopy(conn, SqlBulkCopyOptions.Default, tx)
                    {
                        DestinationTableName = "dbo.CI_SavingsMonthly",
                        BatchSize = 5000,
                        BulkCopyTimeout = 120
                    };
                    foreach (DataColumn col in dt.Columns)
                        bulk.ColumnMappings.Add(col.ColumnName, col.ColumnName);
                    await bulk.WriteToServerAsync(dt, ct);
                }

                tx.Commit();
            }
            catch
            {
                tx.Rollback();
                throw;
            }

            summary.Success = true;
            summary.ReferenceMappingsCount = refMappings.Count;
            summary.ProjectsImported = projects.Count;
            summary.MonthlyRecordsImported = monthlyRows.Count;
            summary.ReportMonth = reportMonth;
            summary.FiscalYear = fiscalYear;
            summary.Message = $"Berhasil mengimpor {projects.Count:N0} project & {monthlyRows.Count:N0} data bulanan 12M rolling ({reportMonth} FY{fiscalYear}). Initial savings baseline terjaga.";
        }
        catch (Exception ex)
        {
            summary.Success = false;
            summary.Message = $"Gagal impor Excel: {ex.Message}";
        }

        return summary;
    }

    // Enforces 12-month savings window (Actual non-zero months + Forecast months = 12); rolls Forecast forward when Actual = 0
    private static List<SavingsMonthlyPoint> NormalizeRolling12Months(
        List<SavingsMonthlyPoint> rawActuals,
        List<SavingsMonthlyPoint> rawFcsts,
        string projectStatus,
        string savingStatus,
        decimal runRateSavingsUsd)
    {
        var result = new List<SavingsMonthlyPoint>(rawActuals);
        bool isClosed = projectStatus.Contains("Cancel", StringComparison.OrdinalIgnoreCase)
            || savingStatus.Equals("Expired", StringComparison.OrdinalIgnoreCase);

        if (isClosed || rawFcsts.Count == 0)
            return result;

        int targetFcstCount = Math.Max(0, StandardRollingMonths - rawActuals.Count);
        if (targetFcstCount == 0)
            return result;

        var orderedFcst = rawFcsts.OrderBy(f => f.PeriodDate).ToList();
        if (orderedFcst.Count >= targetFcstCount)
        {
            result.AddRange(orderedFcst.Take(targetFcstCount));
            return result;
        }

        // Extend forecast forward so Actual + Forecast = exactly 12 months
        result.AddRange(orderedFcst);
        var lastFcst = orderedFcst[^1];
        decimal rollRate = lastFcst.AmountUsd != 0m
            ? lastFcst.AmountUsd
            : (runRateSavingsUsd > 0m ? Math.Round(runRateSavingsUsd / StandardRollingMonths, 2) : 0m);

        var existingDates = new HashSet<DateTime>(result.Select(x => x.PeriodDate));
        DateTime nextDate = lastFcst.PeriodDate.AddMonths(1);
        int needed = targetFcstCount - orderedFcst.Count;

        for (int i = 0; i < needed; i++)
        {
            while (existingDates.Contains(nextDate))
                nextDate = nextDate.AddMonths(1);

            result.Add(new SavingsMonthlyPoint
            {
                ProjectID = lastFcst.ProjectID,
                Department = lastFcst.Department,
                PeriodDate = nextDate,
                PeriodYear = nextDate.Year,
                PeriodMonth = nextDate.Month,
                ValueType = "FCST",
                AmountUsd = Math.Round(rollRate, 2),
                IsAutoRolled = true
            });
            existingDates.Add(nextDate);
            nextDate = nextDate.AddMonths(1);
        }

        return result;
    }

    private static string ResolveDepartment(
        string productLine,
        string businessUnit,
        Dictionary<string, (string ProductLine, string Bu, string Dept)> refMap,
        Dictionary<string, string> buToDept)
    {
        if (!string.IsNullOrWhiteSpace(productLine))
        {
            if (refMap.TryGetValue(productLine, out var exact))
                return exact.Dept;

            var prefixMatch = refMap.Values
                .Where(v => productLine.StartsWith(v.ProductLine, StringComparison.OrdinalIgnoreCase)
                         || v.ProductLine.StartsWith(productLine, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(v => v.ProductLine.Length)
                .FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(prefixMatch.Dept))
                return prefixMatch.Dept;
        }

        if (!string.IsNullOrWhiteSpace(businessUnit) && buToDept.TryGetValue(businessUnit, out var mappedDiv))
            return NormalizeDivisionName(mappedDiv, productLine);

        return NormalizeDivisionName(businessUnit, productLine);
    }

    private static string NormalizeDivisionName(string? divisionOrBu, string? productLine)
    {
        string d = (divisionOrBu ?? string.Empty).Trim();
        string pl = (productLine ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(d)
            || d.Equals("Total Product Lines", StringComparison.OrdinalIgnoreCase)
            || pl.Equals("General", StringComparison.OrdinalIgnoreCase))
        {
            return "General";
        }
        return d;
    }

    private static int FindCol(IXLWorksheet ws, int headerRow, int maxCol, string keyword, int fallback, bool preferExact = false)
    {
        if (preferExact)
        {
            for (int c = 1; c <= maxCol; c++)
            {
                if (ws.Cell(headerRow, c).GetString().Trim().Equals(keyword, StringComparison.OrdinalIgnoreCase))
                    return c;
            }
        }
        for (int c = 1; c <= maxCol; c++)
        {
            if (ws.Cell(headerRow, c).GetString().Contains(keyword, StringComparison.OrdinalIgnoreCase))
                return c;
        }
        return fallback;
    }

    private static decimal TryGetDecimal(IXLCell cell)
    {
        try
        {
            if (cell.IsEmpty()) return 0m;
            if (cell.DataType == XLDataType.Number) return Convert.ToDecimal(cell.GetDouble());
            if (decimal.TryParse(cell.GetString().Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out var d)) return d;
        }
        catch { }
        return 0m;
    }

    private static int DetectFiscalYear(string titleCell, string fileName)
    {
        var m4 = Regex.Match($"{titleCell} {fileName}", @"\b(20\d{2})\b");
        if (m4.Success && int.TryParse(m4.Groups[1].Value, out int y4)) return y4;
        var mFy = Regex.Match($"{titleCell} {fileName}", @"FY(\d{2})", RegexOptions.IgnoreCase);
        if (mFy.Success && int.TryParse(mFy.Groups[1].Value, out int y2)) return 2000 + y2;
        return 0;
    }

    private static string Truncate(string s, int max) => string.IsNullOrEmpty(s) ? string.Empty : (s.Length <= max ? s : s[..max]);
}
