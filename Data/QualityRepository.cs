using System.Globalization;
using Dapper;
using LssTraining.Web.Models;

namespace LssTraining.Web.Data;

public sealed class QualityRepository(IDbConnectionFactory connectionFactory)
{
    public const int BaselineMonths = 6;
    public const decimal MinYieldGainPp = 0.5m;
    public const decimal MinHoursReduction = 0.10m;
    public const decimal MinMonthlyQtyIn = 100m;
    public const decimal MinBaselineHours = 1m;

    public async Task<QualityDashboard> GetDashboardAsync(QualityFilter filter, CancellationToken ct = default)
    {
        using var connection = connectionFactory.CreateConnection();

        bool exists = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT CASE WHEN OBJECT_ID('dbo.CI_QualityMonthly', 'U') IS NULL THEN 0 ELSE 1 END", cancellationToken: ct)) == 1;
        if (!exists)
            return new QualityDashboard { Filter = filter, TableExists = false };

        var all = (await connection.QueryAsync<QualityMonthlyRow>(new CommandDefinition("""
            SELECT PeriodYear, PeriodMonth, Division, DeviceCode, DeviceName, DeviceGroupName, DeviceFamily,
                   TotalLots, QtyIn, QtyOutFpy, QtyOutFinal, QtyReworkOut, QtyRetest, QtyReclaimIn, QtyReclaimOut,
                   ReworkHours, ReclaimHours, LastSyncDate
            FROM dbo.CI_QualityMonthly
            WHERE PeriodYear >= 2026
            """, cancellationToken: ct))).ToList();

        var divisions = all.Select(r => r.Division).Distinct().OrderBy(x => x).ToList();
        var years = all.Select(r => (int)r.PeriodYear).Distinct().OrderBy(x => x).ToList();

        // Cascading filter: Division -> Group -> Device (invalid selections are dropped)
        if (!string.IsNullOrWhiteSpace(filter.Division) && !divisions.Contains(filter.Division)) filter.Division = null;
        var byDivision = all.Where(r => filter.Division == null || r.Division == filter.Division).ToList();

        var groups = byDivision.Select(r => r.GroupKey).Distinct().OrderBy(x => x).ToList();
        if (!string.IsNullOrWhiteSpace(filter.Group) && !groups.Contains(filter.Group)) filter.Group = null;
        var byGroup = byDivision.Where(r => filter.Group == null || r.GroupKey == filter.Group).ToList();

        var devices = byGroup.GroupBy(r => r.DeviceCode)
            .Select(g => (g.Key, g.Select(x => x.DeviceName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n))))
            .OrderBy(x => x.Key).ToList();
        if (!string.IsNullOrWhiteSpace(filter.Device) && devices.All(d => d.Key != filter.Device)) filter.Device = null;
        var scope = byGroup.Where(r => filter.Device == null || r.DeviceCode == filter.Device).ToList();

        if (filter.Year != 0 && !years.Contains(filter.Year)) filter.Year = 0;
        var periodScope = scope.Where(r => filter.Year == 0 || r.PeriodYear == filter.Year).ToList();

        var trend = periodScope.GroupBy(r => r.Period).OrderBy(g => g.Key)
            .Select(g => new QualityTrendPoint { Period = g.Key, Data = QualityAggregate.From(g) }).ToList();

        var groupRows = periodScope.GroupBy(r => (r.Division, r.GroupKey))
            .Select(g => new QualityGroupRow
            {
                Division = g.Key.Division,
                GroupName = g.Key.GroupKey,
                Data = QualityAggregate.From(g),
                Devices = g.GroupBy(r => r.DeviceCode).Select(d => new QualityDeviceRow
                {
                    Division = g.Key.Division,
                    DeviceCode = d.Key,
                    DeviceName = d.Select(x => x.DeviceName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)),
                    Family = d.Select(x => x.DeviceFamily).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)),
                    Data = QualityAggregate.From(d)
                }).OrderByDescending(d => d.Data.QtyIn).ToList()
            })
            .OrderBy(g => g.Division).ThenByDescending(g => g.Data.QtyIn).ToList();

        // Improvements always evaluated on full history (not limited by Year filter)
        var evalMonth = ResolveEvaluationMonth(all);
        var improvements = evalMonth.HasValue ? DetectImprovements(byGroup, evalMonth.Value) : [];

        return new QualityDashboard
        {
            Filter = filter,
            Years = years,
            Divisions = divisions,
            Groups = groups,
            Devices = devices.Select(d => (d.Key, d.Item2)).ToList(),
            Summary = QualityAggregate.From(periodScope),
            Trend = trend,
            GroupRows = groupRows,
            Improvements = improvements,
            LastSync = all.Count > 0 ? all.Max(r => r.LastSyncDate) : null,
            EvaluationMonth = evalMonth,
            TableExists = true
        };
    }

    // Latest fully closed month (current calendar month is partial)
    private static DateTime? ResolveEvaluationMonth(List<QualityMonthlyRow> rows)
    {
        var currentMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        var closed = rows.Select(r => r.Period).Where(p => p < currentMonth).ToList();
        return closed.Count > 0 ? closed.Max() : null;
    }

    private static List<QualityImprovement> DetectImprovements(List<QualityMonthlyRow> rows, DateTime evalMonth)
    {
        var result = new List<QualityImprovement>();

        foreach (var g in rows.GroupBy(r => (r.Division, r.GroupKey)))
            result.AddRange(Evaluate(g.ToList(), evalMonth, "Group", g.Key.Division, g.Key.GroupKey, null, null));

        foreach (var d in rows.GroupBy(r => (r.Division, r.DeviceCode)))
        {
            var list = d.ToList();
            var name = list.Select(x => x.DeviceName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));
            var label = string.IsNullOrWhiteSpace(name) ? d.Key.DeviceCode : $"{d.Key.DeviceCode} · {name}";
            result.AddRange(Evaluate(list, evalMonth, "Device", d.Key.Division, label, d.Key.DeviceCode, list[0].GroupKey));
        }

        return result
            .OrderByDescending(i => i.SustainMonths)
            .ThenBy(i => i.Level == "Group" ? 0 : 1)
            .ThenByDescending(i => Math.Abs(i.Metric == QualityMetric.Yield ? i.Delta : i.DeltaPercent))
            .ToList();
    }

    private static IEnumerable<QualityImprovement> Evaluate(
        List<QualityMonthlyRow> rows, DateTime evalMonth, string level, string division, string name, string? deviceCode, string? groupName)
    {
        var monthly = rows.GroupBy(r => r.Period).ToDictionary(g => g.Key, g => QualityAggregate.From(g));

        foreach (var metric in new[] { QualityMetric.Yield, QualityMetric.ReworkHours, QualityMetric.ReclaimHours })
        {
            foreach (var k in new[] { 3, 2 })
            {
                var hit = TryEvaluate(monthly, evalMonth, k, metric);
                if (hit == null) continue;

                yield return new QualityImprovement
                {
                    Metric = metric,
                    Level = level,
                    Division = division,
                    Name = name,
                    DeviceCode = deviceCode,
                    GroupName = groupName,
                    Baseline = hit.Value.Baseline,
                    Current = hit.Value.Current,
                    SustainMonths = k,
                    BaselineLabel = $"{Fmt(hit.Value.BaseStart)} – {Fmt(hit.Value.BaseEnd)}",
                    SustainLabel = $"{Fmt(evalMonth.AddMonths(1 - k))} – {Fmt(evalMonth)}",
                    Recent = hit.Value.Recent,
                    History = hit.Value.History
                };
                break;
            }
        }
    }

    private static (decimal Baseline, decimal Current, DateTime BaseStart, DateTime BaseEnd, List<(string, decimal)> Recent, List<QualityHistoryPoint> History)?
        TryEvaluate(Dictionary<DateTime, QualityAggregate> monthly, DateTime evalMonth, int k, QualityMetric metric)
    {
        var sustainMonths = Enumerable.Range(0, k).Select(i => evalMonth.AddMonths(i - k + 1)).ToList();
        var baseEnd = sustainMonths[0].AddMonths(-1);
        var baseStart = baseEnd.AddMonths(1 - BaselineMonths);
        var baseMonths = Enumerable.Range(0, BaselineMonths).Select(i => baseStart.AddMonths(i))
            .Where(monthly.ContainsKey).ToList();

        if (baseMonths.Count < 4 || sustainMonths.Any(m => !monthly.ContainsKey(m))) return null;

        if (metric == QualityMetric.Yield)
        {
            var baseAgg = QualityAggregateSum(baseMonths.Select(m => monthly[m]));
            if (baseAgg.QtyIn <= 0 || baseAgg.OverallYield == null) return null;
            decimal baseline = baseAgg.OverallYield.Value;

            var history = new List<QualityHistoryPoint>();
            foreach (var m in baseMonths)
            {
                var v = monthly[m].OverallYield;
                if (v.HasValue) history.Add(new QualityHistoryPoint(Fmt(m), v.Value, false));
            }

            var recent = new List<(string, decimal)>();
            foreach (var m in sustainMonths)
            {
                var a = monthly[m];
                if (a.QtyIn < MinMonthlyQtyIn || a.OverallYield == null || a.OverallYield.Value < baseline + MinYieldGainPp) return null;
                recent.Add((Fmt(m), a.OverallYield.Value));
                history.Add(new QualityHistoryPoint(Fmt(m), a.OverallYield.Value, true));
            }
            var current = QualityAggregateSum(sustainMonths.Select(m => monthly[m])).OverallYield ?? 0;
            return (baseline, current, baseStart, baseEnd, recent, history);
        }
        else
        {
            Func<QualityAggregate, decimal?> pick = metric == QualityMetric.ReworkHours
                ? a => a.HasReworkHours ? a.ReworkHours : null
                : a => a.HasReclaimHours ? a.ReclaimHours : null;

            var basePairs = baseMonths.Select(m => (Month: m, Val: pick(monthly[m]))).Where(x => x.Val.HasValue).ToList();
            if (basePairs.Count < 4) return null;
            decimal baseline = Math.Round(basePairs.Average(x => x.Val!.Value), 2);
            if (baseline < MinBaselineHours) return null;

            var history = basePairs.Select(x => new QualityHistoryPoint(Fmt(x.Month), Math.Round(x.Val!.Value, 2), false)).ToList();
            var recent = new List<(string, decimal)>();
            foreach (var m in sustainMonths)
            {
                var v = pick(monthly[m]);
                if (!v.HasValue || v.Value > baseline * (1 - MinHoursReduction)) return null;
                var rounded = Math.Round(v.Value, 2);
                recent.Add((Fmt(m), rounded));
                history.Add(new QualityHistoryPoint(Fmt(m), rounded, true));
            }
            return (baseline, Math.Round(recent.Average(x => x.Item2), 2), baseStart, baseEnd, recent, history);
        }
    }

    private static QualityAggregate QualityAggregateSum(IEnumerable<QualityAggregate> items)
    {
        var s = new QualityAggregate();
        foreach (var a in items)
        {
            s.QtyIn += a.QtyIn;
            s.QtyOutFpy += a.QtyOutFpy;
            s.QtyOutFinal += a.QtyOutFinal;
        }
        return s;
    }

    private static string Fmt(DateTime d) => d.ToString("MMM yy", CultureInfo.InvariantCulture);
}
