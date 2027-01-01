using System;
using System.Collections.Generic;
using System.Globalization;

namespace LssTraining.Web.Models;

public class SavingsTrackerFilter
{
    public int? Year { get; set; }
    public string? Department { get; set; }
    public string? ProductLine { get; set; }
    public string? ProjectStatus { get; set; }
    public string? SavingStatus { get; set; }
    public string? ProductivityRule { get; set; }
    public string? SearchTerm { get; set; }
    public string ChartMode { get; set; } = "Monthly";
}

public class SavingsProjectRow
{
    public string ProjectID { get; set; } = string.Empty;
    public string ProjectName { get; set; } = string.Empty;
    public string ProjectStatus { get; set; } = string.Empty;
    public string SavingStatus { get; set; } = string.Empty;
    public string ProjectLead { get; set; } = string.Empty;
    public string ProductLine { get; set; } = string.Empty;
    public string Department { get; set; } = string.Empty;
    public string BusinessUnit { get; set; } = string.Empty;
    public string ProductivityRule { get; set; } = string.Empty;
    public string SavingsType { get; set; } = string.Empty;
    public string Site { get; set; } = string.Empty;
    public string SustainEta { get; set; } = string.Empty;
    public string SdaisStatus { get; set; } = string.Empty;

    // Immutable initial commitment locked on first appearance of ProjectID
    public DateTime? InitialCommitmentMonth { get; set; }
    public decimal InitialSavingsUsd { get; set; }
    public decimal InitialTotal12MUsd { get; set; }
    public string InitialSourceFile { get; set; } = string.Empty;

    // 12-month rolling tracking window counts (Actual + Forecast = 12M)
    public int ActualMonthsCount { get; set; }
    public int ForecastMonthsCount { get; set; }
    public int TotalTrackedMonths => ActualMonthsCount + ForecastMonthsCount;

    public decimal RunRateSavingsUsd { get; set; }
    public decimal PlanTotalUsd { get; set; }
    public decimal ActualPriorYearUsd { get; set; }
    public decimal ActualYtdUsd { get; set; }
    public decimal ForecastRemainingUsd { get; set; }
    public decimal ForecastFutureUsd { get; set; }
    public decimal TotalActualUsd { get; set; }
    public decimal TotalForecastUsd { get; set; }
    public decimal TotalSavingsUsd { get; set; }
    public int FiscalYear { get; set; }
    public string ReportMonth { get; set; } = string.Empty;
    public string SourceFile { get; set; } = string.Empty;
    public DateTime LastSyncDate { get; set; }

    public string InitialCommitmentLabel => InitialCommitmentMonth.HasValue
        ? InitialCommitmentMonth.Value.ToString("MMM yyyy", CultureInfo.InvariantCulture)
        : "-";

    // Selected-year dynamic actual & forecast computed from CI_SavingsMonthly
    public decimal SelectedActualUsd { get; set; }
    public decimal SelectedForecastUsd { get; set; }
    public decimal SelectedTotalUsd => SelectedActualUsd + SelectedForecastUsd;
}

public class SavingsMonthlyPoint
{
    public string ProjectID { get; set; } = string.Empty;
    public string Department { get; set; } = string.Empty;
    public DateTime PeriodDate { get; set; }
    public int PeriodYear { get; set; }
    public int PeriodMonth { get; set; }
    public string ValueType { get; set; } = "ACTUAL";
    public decimal AmountUsd { get; set; }
    public bool IsAutoRolled { get; set; }
}

public class DepartmentSavingsSummary
{
    public string Department { get; set; } = string.Empty;
    public int ProjectCount { get; set; }
    public int ActiveProjects { get; set; }
    public int CompletedProjects { get; set; }
    public decimal ActualUsd { get; set; }
    public decimal ForecastUsd { get; set; }
    public decimal TotalUsd => ActualUsd + ForecastUsd;
    public decimal SharePercent { get; set; }
}

public class SavingsTrackerDashboardResult
{
    public bool HasData { get; set; }
    public bool HasDatabaseError { get; set; }
    public string? ErrorMessage { get; set; }
    public int SelectedYear { get; set; }
    public string ReportMonth { get; set; } = "-";
    public string SourceFile { get; set; } = "-";
    public DateTime? LastSyncDate { get; set; }

    public int TotalProjects { get; set; }
    public int CompletedProjects { get; set; }
    public int WipProjects { get; set; }
    public int CanceledProjects { get; set; }
    public decimal TotalActualUsd { get; set; }
    public decimal TotalForecastUsd { get; set; }
    public decimal TotalCombinedUsd => TotalActualUsd + TotalForecastUsd;
    public decimal TotalPlanUsd { get; set; }
    public decimal TotalRunRateUsd { get; set; }
    public decimal RealizationPercent => TotalCombinedUsd > 0 ? Math.Round((TotalActualUsd / TotalCombinedUsd) * 100m, 1) : 0m;
    public string TopDepartmentName { get; set; } = "-";
    public decimal TopDepartmentUsd { get; set; }

    public List<int> AvailableYears { get; set; } = new();
    public List<string> AvailableDepartments { get; set; } = new();
    public List<string> AvailableProductLines { get; set; } = new();
    public Dictionary<string, List<string>> ProductLinesByDepartment { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string? EffectiveProductLine { get; set; }
    public List<string> AvailableProjectStatuses { get; set; } = new();
    public List<string> AvailableSavingStatuses { get; set; } = new();
    public List<string> AvailableProductivityRules { get; set; } = new();

    public List<DepartmentSavingsSummary> DepartmentSummaries { get; set; } = new();
    public List<SavingsProjectRow> Projects { get; set; } = new();
    public string TrendChartJson { get; set; } = "{}";
    public string ActualVsFcstChartJson { get; set; } = "{}";
    public string DepartmentShareJson { get; set; } = "{}";
    public string ProjectMonthlyMapJson { get; set; } = "{}";
}

public class SavingsImportSummary
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public int ReferenceMappingsCount { get; set; }
    public int ProjectsImported { get; set; }
    public int MonthlyRecordsImported { get; set; }
    public string ReportMonth { get; set; } = string.Empty;
    public int FiscalYear { get; set; }
}
