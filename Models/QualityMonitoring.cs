namespace LssTraining.Web.Models;

public sealed class QualityFilter
{
    public int Year { get; set; }
    public string? Division { get; set; }
    public string? Group { get; set; }
    public string? Device { get; set; }
}

public sealed class QualityMonthlyRow
{
    public short PeriodYear { get; init; }
    public byte PeriodMonth { get; init; }
    public string Division { get; init; } = "";
    public string DeviceCode { get; init; } = "";
    public string? DeviceName { get; init; }
    public string? DeviceGroupName { get; init; }
    public string? DeviceFamily { get; init; }
    public int TotalLots { get; init; }
    public decimal QtyIn { get; init; }
    public decimal QtyOutFpy { get; init; }
    public decimal QtyOutFinal { get; init; }
    public decimal QtyReworkOut { get; init; }
    public decimal QtyRetest { get; init; }
    public decimal QtyReclaimIn { get; init; }
    public decimal QtyReclaimOut { get; init; }
    public decimal? ReworkHours { get; init; }
    public decimal? ReclaimHours { get; init; }
    public DateTime LastSyncDate { get; init; }

    public DateTime Period => new(PeriodYear, PeriodMonth, 1);
    public string GroupKey => string.IsNullOrWhiteSpace(DeviceGroupName) ? "(Ungrouped)" : DeviceGroupName!;
}

// Aggregated quality figures for any slice (plant, group, device, month)
public sealed class QualityAggregate
{
    public int Lots { get; set; }
    public decimal QtyIn { get; set; }
    public decimal QtyOutFpy { get; set; }
    public decimal QtyOutFinal { get; set; }
    public decimal QtyReworkOut { get; set; }
    public decimal QtyReclaimIn { get; set; }
    public decimal QtyReclaimOut { get; set; }
    public decimal ReworkHours { get; set; }
    public decimal ReclaimHours { get; set; }
    public bool HasReworkHours { get; set; }
    public bool HasReclaimHours { get; set; }

    public decimal? Fpy => QtyIn > 0 ? Math.Round(QtyOutFpy * 100m / QtyIn, 2) : null;
    public decimal? OverallYield => QtyIn > 0 ? Math.Round(QtyOutFinal * 100m / QtyIn, 2) : null;
    public decimal? ReclaimRecovery => QtyReclaimIn > 0 ? Math.Round(QtyReclaimOut * 100m / QtyReclaimIn, 2) : null;

    public static QualityAggregate From(IEnumerable<QualityMonthlyRow> rows)
    {
        var a = new QualityAggregate();
        foreach (var r in rows)
        {
            a.Lots += r.TotalLots;
            a.QtyIn += r.QtyIn;
            a.QtyOutFpy += r.QtyOutFpy;
            a.QtyOutFinal += r.QtyOutFinal;
            a.QtyReworkOut += r.QtyReworkOut;
            a.QtyReclaimIn += r.QtyReclaimIn;
            a.QtyReclaimOut += r.QtyReclaimOut;
            if (r.ReworkHours.HasValue) { a.ReworkHours += r.ReworkHours.Value; a.HasReworkHours = true; }
            if (r.ReclaimHours.HasValue) { a.ReclaimHours += r.ReclaimHours.Value; a.HasReclaimHours = true; }
        }
        return a;
    }
}

public sealed class QualityTrendPoint
{
    public DateTime Period { get; init; }
    public string Label => Period.ToString("MMM yy", System.Globalization.CultureInfo.InvariantCulture);
    public QualityAggregate Data { get; init; } = new();
}

public sealed class QualityDeviceRow
{
    public string Division { get; init; } = "";
    public string DeviceCode { get; init; } = "";
    public string? DeviceName { get; init; }
    public string? Family { get; init; }
    public QualityAggregate Data { get; init; } = new();
}

public sealed class QualityGroupRow
{
    public string Division { get; init; } = "";
    public string GroupName { get; init; } = "";
    public QualityAggregate Data { get; init; } = new();
    public List<QualityDeviceRow> Devices { get; init; } = [];
}

public enum QualityMetric { Yield, ReworkHours, ReclaimHours }

public sealed record QualityHistoryPoint(string Label, decimal Value, bool IsSustain);

// Sustained improvement: 6-month baseline vs the latest 2-3 consecutive months
public sealed class QualityImprovement
{
    public QualityMetric Metric { get; init; }
    public string Level { get; init; } = "Device";
    public string Division { get; init; } = "";
    public string Name { get; init; } = "";
    public string? DeviceCode { get; init; }
    public string? GroupName { get; init; }
    public decimal Baseline { get; init; }
    public decimal Current { get; init; }
    public int SustainMonths { get; init; }
    public string BaselineLabel { get; init; } = "";
    public string SustainLabel { get; init; } = "";
    public List<(string Label, decimal Value)> Recent { get; init; } = [];
    public List<QualityHistoryPoint> History { get; init; } = [];

    public string GroupKey => Level == "Group" ? Name : (GroupName ?? "(Ungrouped)");
    public decimal Delta => Current - Baseline;
    public decimal DeltaPercent => Baseline != 0 ? Math.Round((Current - Baseline) * 100m / Baseline, 1) : 0;
}

public sealed class QualityDashboard
{
    public QualityFilter Filter { get; init; } = new();
    public List<int> Years { get; init; } = [];
    public List<string> Divisions { get; init; } = [];
    public List<string> Groups { get; init; } = [];
    public List<(string Code, string? Name)> Devices { get; init; } = [];
    public QualityAggregate Summary { get; init; } = new();
    public List<QualityTrendPoint> Trend { get; init; } = [];
    public List<QualityGroupRow> GroupRows { get; init; } = [];
    public List<QualityImprovement> Improvements { get; init; } = [];
    public DateTime? LastSync { get; init; }
    public DateTime? EvaluationMonth { get; init; }
    public bool TableExists { get; init; }
    public string? ErrorMessage { get; init; }
}
