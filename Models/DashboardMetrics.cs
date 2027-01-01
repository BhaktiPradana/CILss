using System;
using System.Collections.Generic;

namespace LssTraining.Web.Models;

public sealed record DashboardMetrics(
    int TotalParticipants,
    int ActiveEnrollments,
    int CompletedEnrollments,
    decimal OverallCompletionRate,
    int GreenBeltReviewsComplete,
    int GreenBeltReviewsTotal);

public sealed record ProgramSummary(
    int Id,
    string Name,
    string ShortName,
    string Description,
    int ParticipantCount,
    int CompletedCount,
    int InProgressCount,
    decimal CompletionRate,
    string AccentClass);

public sealed record ActivityItem(
    string Description,
    string? ActorName,
    DateTime CreatedAt,
    string Type);

public sealed record ParticipantRoadmap(
    int ParticipantId,
    string EmployeeId,
    string FullName,
    string? Department,
    string ProgramName,
    string? DmaicStage,
    int ReviewNumber,
    int StageIndex,
    int? GreenBeltEnrollmentId,
    IReadOnlyList<GreenBeltReview>? Reviews = null,
    int CompletedModulesCount = 0,
    int TotalModulesCount = 0,
    string EnrollmentStatus = "In Progress",
    bool IsCertified = false)
{
    public int RemainingModulesCount => Math.Max(0, TotalModulesCount - CompletedModulesCount);
    public bool IsCompletedTraining => (TotalModulesCount > 0 && CompletedModulesCount >= TotalModulesCount) || EnrollmentStatus == "Completed";
    public bool IsInTraining => !IsCertified && !IsCompletedTraining;

    public string ModuleProgressSummary => TotalModulesCount == 0
        ? "0 Modules"
        : CompletedModulesCount == 0
            ? $"Module 0/{TotalModulesCount} ({RemainingModulesCount} module(s) remaining)"
            : IsCompletedTraining
                ? $"Complete ({CompletedModulesCount}/{TotalModulesCount} Modules · 0 remaining)"
                : $"Module {CompletedModulesCount} of {TotalModulesCount} ({RemainingModulesCount} module(s) remaining)";
}

// Unified cross-system executive overview model for the main Dashboard Command Center
public sealed class EnterpriseHubOverview
{
    // 1. AMCI Savings Tracker
    public int SavingsFiscalYear { get; set; } = DateTime.Today.Year;
    public string SavingsReportMonth { get; set; } = "-";
    public int SavingsTotalProjects { get; set; }
    public int SavingsWipProjects { get; set; }
    public int SavingsCompletedProjects { get; set; }
    public decimal SavingsActualUsd { get; set; }
    public decimal SavingsForecastUsd { get; set; }
    public decimal SavingsCombinedUsd => SavingsActualUsd + SavingsForecastUsd;
    public decimal SavingsRealizationPct => SavingsCombinedUsd > 0 ? Math.Round((SavingsActualUsd / SavingsCombinedUsd) * 100m, 1) : 0m;
    public string TopSavingsDivision { get; set; } = "-";
    public decimal TopSavingsDivisionUsd { get; set; }
    public List<(string Division, decimal ActualUsd, decimal ForecastUsd, int Projects)> SavingsByDivision { get; set; } = new();

    // 2. Shopfloor Live WIP
    public double LiveWipTotalQty { get; set; }
    public int LiveWipTotalLots { get; set; }
    public double LiveWipTrinQty { get; set; }
    public double LiveWipTrotQty { get; set; }
    public double LiveWipHoldQty { get; set; }
    public int LiveWipOverMaxAlerts { get; set; }
    public DateTime? LiveWipLastSync { get; set; }

    // 3. Capacity & Weekly Demand
    public int CapacityDevicesCount { get; set; }
    public int CapacityRoutingStepsCount { get; set; }
    public int ActiveEmployeesCount { get; set; }
    public int TotalMachinesCount { get; set; }
    public int WeeklyDemandDevicesCount { get; set; }
    public decimal CurrentWeekDemandQty { get; set; }

    // 4. Electricity & Energy Efficiency
    public decimal AvgDailyKwhRecent { get; set; }
    public decimal BaselineJanJun2026Kwh { get; set; }
    public DateTime? LatestEnergyDate { get; set; }
    public int MappedMachinesCount { get; set; }
    public int MonitoredDbsCount { get; set; }
    public int EnergyImprovementCount { get; set; }
    public decimal EnergySavedKwhPerDay { get; set; }

    // 5. Serialized JSON payloads for instant client-side Spotlight Chart switching
    public string SpotlightChartsJson { get; set; } = "{}";
}
