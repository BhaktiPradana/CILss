using ClosedXML.Excel;
using LssTraining.Web.Common;
using LssTraining.Web.Data;
using LssTraining.Web.Models;
using LssTraining.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace LssTraining.Web.Pages.Electricity
{
    public class IndexModel : PageModel
    {
        private static readonly DateTime Baseline2026Start = new(2026, 1, 1);
        private static readonly DateTime Baseline2026End = new(2026, 6, 30);

        private readonly KwhRepository _kwhRepo;
        private readonly IEnergyAnomalyService _anomalyService;

        public IndexModel(KwhRepository kwhRepo, IEnergyAnomalyService anomalyService)
        {
            _kwhRepo = kwhRepo;
            _anomalyService = anomalyService;
        }

        [BindProperty(SupportsGet = true)]
        public string? Building { get; set; }

        [BindProperty(SupportsGet = true)]
        public string? Floor { get; set; }

        [BindProperty(SupportsGet = true)]
        public string? SearchTerm { get; set; }

        [BindProperty(SupportsGet = true)]
        public string? SelectedMeter { get; set; }

        [BindProperty(SupportsGet = true)]
        public string ViewMode { get; set; } = "Daily";

        [BindProperty(SupportsGet = true)]
        public bool OnlyAbnormal { get; set; }

        [BindProperty(SupportsGet = true)]
        public DateTime StartDate { get; set; } = DateTime.Today.AddDays(-14);

        [BindProperty(SupportsGet = true)]
        public DateTime EndDate { get; set; } = DateTime.Today;

        [BindProperty(SupportsGet = true)]
        public decimal? ManualBaseline { get; set; }

        public decimal ChartBaselineAverage { get; set; }

        public List<SelectListItem> BuildingOptions { get; set; } = new();
        public List<SelectListItem> FloorOptions { get; set; } = new();
        public List<SelectListItem> MeterOptions { get; set; } = new();

        public List<ElectricityCardDto> Cards { get; set; } = new();
        public Dictionary<string, List<ElectricityCardDto>> CardsByFloor { get; set; } = new();
        public ElectricityDashboardSummary Summary { get; set; } = new();
        public List<KwhRecord> Records { get; set; } = new();
        public EnergyAnomalySummary AnomalySummary { get; set; } = new();
        public string ChartDataJson { get; set; } = "{}";
        public bool HasDatabaseError { get; set; }

        public async Task OnGetAsync()
        {

            if (StartDate > EndDate)
            {
                var temp = StartDate;
                StartDate = EndDate;
                EndDate = temp;
            }

            BuildingOptions = new List<SelectListItem>
            {
                new("All Buildings", ""),
                new(ElectricityCatalog.Building207, ElectricityCatalog.Building207),
                new(ElectricityCatalog.Building209, ElectricityCatalog.Building209),
                new(ElectricityCatalog.Building238, ElectricityCatalog.Building238)
            };

            var validFloors = ElectricityCardCatalog.GetFloors(Building);
            FloorOptions = new List<SelectListItem> { new("All Floors & Sections", "") };
            foreach (var f in validFloors)
            {
                FloorOptions.Add(new SelectListItem(f, f));
            }

            if (!string.IsNullOrEmpty(Floor) && !validFloors.Contains(Floor, StringComparer.OrdinalIgnoreCase))
            {
                Floor = null;
            }

            MeterOptions = new List<SelectListItem> { new("All Distribution Boards", "") };
            var allItemsForDropdown = ElectricityCardCatalog.GetAllItems(Building, Floor);
            foreach (var m in allItemsForDropdown)
            {
                MeterOptions.Add(new SelectListItem($"{m.DisplayName} ({m.Floor})", m.MeterName));
            }

            var actualEndDate = ViewMode == "Hourly" ? EndDate.Date.AddDays(1).AddSeconds(-1) : EndDate;
            var selectedCatalogItem = !string.IsNullOrEmpty(SelectedMeter) ? ElectricityCardCatalog.FindItem(SelectedMeter) : null;
            string? queryMeter = selectedCatalogItem?.IsAccumulated == true ? null : SelectedMeter;
            try
            {
                if (ViewMode == "Hourly")
                {
                    Records = await _kwhRepo.GetHourlyDataAsync(StartDate, actualEndDate, queryMeter);
                }
                else
                {
                    Records = await _kwhRepo.GetDailyDataAsync(StartDate, actualEndDate, queryMeter);
                }
            }
            catch
            {
                HasDatabaseError = true;
                Records = new List<KwhRecord>();
            }

            if (Records == null || Records.Count == 0)
            {
                HasDatabaseError = true;
                Records = KwhRepository.GeneratePreviewData(StartDate, actualEndDate, ViewMode);
            }

            Dictionary<string, decimal> baselineAvgByMeter;
            try
            {
                baselineAvgByMeter = await _kwhRepo.GetBaselineDailyAveragesAsync(Baseline2026Start, Baseline2026End);
            }
            catch
            {
                baselineAvgByMeter = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            }

            if (HasDatabaseError && baselineAvgByMeter.Count == 0)
            {
                baselineAvgByMeter = KwhRepository.GeneratePreviewBaselineAverages();
            }

            foreach (var rec in Records)
            {
                var cardItem = ElectricityCardCatalog.FindItem(rec.MeterName);
                if (cardItem != null)
                {
                    rec.Floor = cardItem.Floor;
                }
                else
                {
                    var resolved = ElectricityCatalog.ResolveMeter(rec.MeterName);
                    rec.Floor = resolved.Floor;
                }
            }

            var catalogItems = ElectricityCardCatalog.GetAllItems(Building, Floor);

            if (!string.IsNullOrEmpty(SelectedMeter))
            {
                catalogItems = catalogItems.Where(m =>
                    m.MeterName.Equals(SelectedMeter, StringComparison.OrdinalIgnoreCase) ||
                    m.DisplayName.Equals(SelectedMeter, StringComparison.OrdinalIgnoreCase)
                ).ToList();
            }

            if (!string.IsNullOrWhiteSpace(SearchTerm))
            {
                string term = SearchTerm.Trim();
                catalogItems = catalogItems.Where(m =>
                    m.DisplayName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    m.MeterName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    m.Subtitle.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    m.Floor.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    m.Building.Contains(term, StringComparison.OrdinalIgnoreCase)
                ).ToList();
            }

            int daysCount = Math.Max(1, (int)(EndDate.Date - StartDate.Date).TotalDays + 1);

            try
            {
                AnomalySummary = _anomalyService.AnalyzeAnomalies(Records, Building, Floor);
            }
            catch
            {
                AnomalySummary = new EnergyAnomalySummary();
            }

            var recordsByMeter = Records
                .GroupBy(r => r.MeterName.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

            Cards = new List<ElectricityCardDto>();

            foreach (var def in catalogItems)
            {
                string cleanMeter = def.MeterName.Trim();
                string cleanDisplay = def.DisplayName.Trim();

                List<KwhRecord>? matching = null;

                if (def.IsAccumulated && def.ConstituentMeters.Any())
                {
                    var constMeters = new HashSet<string>(def.ConstituentMeters, StringComparer.OrdinalIgnoreCase);
                    var constDisplays = new HashSet<string>(def.ConstituentDisplayNames, StringComparer.OrdinalIgnoreCase);

                    var allConstituentRecs = Records.Where(r =>
                        constMeters.Contains(r.MeterName.Trim()) ||
                        constDisplays.Contains(r.MeterName.Trim()) ||
                        constMeters.Any(cm => r.MeterName.Contains(cm, StringComparison.OrdinalIgnoreCase))
                    ).ToList();

                    matching = allConstituentRecs
                        .GroupBy(r => r.Timestamp)
                        .Select(g => new KwhRecord
                        {
                            Timestamp = g.Key,
                            MeterName = def.MeterName,
                            Usage_kWh = g.Sum(x => x.Usage_kWh),
                            Floor = def.Floor
                        })
                        .OrderBy(r => r.Timestamp)
                        .ToList();
                }
                else
                {
                    recordsByMeter.TryGetValue(cleanMeter, out matching);

                    if (matching == null || !matching.Any())
                    {
                        recordsByMeter.TryGetValue(cleanDisplay, out matching);
                    }

                    if (matching == null || !matching.Any())
                    {
                        matching = Records.Where(r =>
                            r.MeterName.Trim().Equals(cleanMeter, StringComparison.OrdinalIgnoreCase) ||
                            r.MeterName.Trim().Equals(cleanDisplay, StringComparison.OrdinalIgnoreCase) ||
                            r.MeterName.Contains(cleanDisplay, StringComparison.OrdinalIgnoreCase) ||
                            cleanDisplay.Contains(r.MeterName.Trim(), StringComparison.OrdinalIgnoreCase)
                        ).ToList();
                    }
                }

                decimal totalUsage = matching != null ? matching.Sum(r => r.Usage_kWh) : 0m;
                decimal avgDaily = daysCount > 0 ? totalUsage / daysCount : 0m;
                var latestRec = matching?.OrderByDescending(r => r.Timestamp).FirstOrDefault();
                decimal latestVal = latestRec?.Usage_kWh ?? 0m;
                decimal peakVal = matching != null && matching.Any() ? matching.Max(r => r.Usage_kWh) : 0m;
                var sparkline = matching != null
                    ? matching.OrderBy(r => r.Timestamp).Select(r => r.Usage_kWh).TakeLast(8).ToList()
                    : new List<decimal>();

                bool isAnomalous = AnomalySummary.AnomalousMeterNames.Contains(cleanMeter) ||
                                   (def.IsAccumulated && def.ConstituentMeters.Any(cm => AnomalySummary.AnomalousMeterNames.Contains(cm.Trim())));
                string anomSev = isAnomalous
                    ? (AnomalySummary.TopAnomalies.FirstOrDefault(a => a.MeterName.Equals(cleanMeter, StringComparison.OrdinalIgnoreCase))?.Severity ?? "WARNING")
                    : string.Empty;

                decimal h1BaselineDaily = ResolveMeterBaselineDaily(def, baselineAvgByMeter);
                decimal baselineVarPct = h1BaselineDaily > 0
                    ? Math.Round(((avgDaily - h1BaselineDaily) / h1BaselineDaily) * 100m, 1)
                    : 0m;

                Cards.Add(new ElectricityCardDto
                {
                    MeterName = def.MeterName,
                    CardTitle = def.DisplayName,
                    Subtitle = def.Subtitle,
                    Building = def.Building,
                    Floor = def.Floor,
                    PanelType = def.PanelType,
                    Unit = def.Unit,
                    TotalUsage = Math.Round(totalUsage, 2),
                    AverageDaily = Math.Round(avgDaily, 2),
                    BaselineDaily = Math.Round(h1BaselineDaily, 2),
                    BaselineVariancePercent = baselineVarPct,
                    LatestUsage = Math.Round(latestVal, 2),
                    PeakUsage = Math.Round(peakVal, 2),
                    LatestTimestamp = latestRec?.Timestamp,
                    HasData = matching != null && matching.Any(),
                    DataPointsCount = matching?.Count ?? 0,
                    HasAnomaly = isAnomalous,
                    AnomalySeverity = anomSev,
                    Sparkline = sparkline,
                    IsAccumulated = def.IsAccumulated,
                    ConstituentMeters = def.ConstituentMeters,
                    ConstituentDisplayNames = def.ConstituentDisplayNames
                });
            }

            if (OnlyAbnormal)
            {
                Cards = Cards.Where(c => c.HasAnomaly).ToList();
            }

            CardsByFloor = Cards
                .GroupBy(c => c.Floor)
                .ToDictionary(g => g.Key, g => g.ToList());

            var kwhCards = Cards.Where(c => c.Unit == "kWh").ToList();
            var totalKwh = kwhCards.Sum(c => c.TotalUsage);
            var activeCount = Cards.Count(c => c.HasData && c.TotalUsage > 0);
            var peakCard = kwhCards.OrderByDescending(c => c.TotalUsage).FirstOrDefault();

            decimal totalPriorDailyBaseline = kwhCards.Sum(c => c.BaselineDaily);
            decimal overallBaselineVarPct = totalPriorDailyBaseline > 0
                ? Math.Round((((totalKwh / daysCount) - totalPriorDailyBaseline) / totalPriorDailyBaseline) * 100m, 1)
                : 0m;

            Summary = new ElectricityDashboardSummary
            {
                TotalKwh = Math.Round(totalKwh, 1),
                TotalCards = Cards.Count,
                ActiveCards = activeCount,
                AverageDailyKwh = Math.Round(totalKwh / daysCount, 1),
                BaselineDailyKwh = Math.Round(totalPriorDailyBaseline, 1),
                BaselineVariancePercent = overallBaselineVarPct,
                PeakMeterName = peakCard?.CardTitle ?? "-",
                PeakUsage = peakCard?.TotalUsage ?? 0m
            };

            BuildChartJson();
        }

        private void BuildChartJson()
        {
            if (Records == null || Records.Count == 0)
            {
                ChartDataJson = "{}";
                return;
            }

            var accumCard = Cards.FirstOrDefault(c => c.IsAccumulated && (c.MeterName.Equals(SelectedMeter, StringComparison.OrdinalIgnoreCase) || c.CardTitle.Equals(SelectedMeter, StringComparison.OrdinalIgnoreCase)));
            if (accumCard != null)
            {
                var constMeters = new HashSet<string>(accumCard.ConstituentMeters, StringComparer.OrdinalIgnoreCase);
                var constDisplays = new HashSet<string>(accumCard.ConstituentDisplayNames, StringComparer.OrdinalIgnoreCase);

                var accumRecs = Records.Where(r =>
                    constMeters.Contains(r.MeterName.Trim()) ||
                    constDisplays.Contains(r.MeterName.Trim()) ||
                    constMeters.Any(cm => r.MeterName.Contains(cm, StringComparison.OrdinalIgnoreCase))
                ).ToList();

                var tsList = accumRecs.Select(r => r.Timestamp).Distinct().OrderBy(t => t).ToList();
                var catList = tsList.Select(t => ViewMode == "Hourly" ? t.ToString("dd MMM HH:mm") : t.ToString("dd MMM yyyy")).ToList();

                var sList = new List<object>();

                var totalByTs = accumRecs.GroupBy(r => r.Timestamp).ToDictionary(g => g.Key, g => g.Sum(r => r.Usage_kWh));
                sList.Add(new
                {
                    name = accumCard.CardTitle + " (Total)",
                    data = tsList.Select(t => totalByTs.TryGetValue(t, out var v) ? v : 0m).ToList()
                });

                foreach (var cm in accumCard.ConstituentMeters)
                {
                    var cmRecs = accumRecs.Where(r => r.MeterName.Trim().Equals(cm, StringComparison.OrdinalIgnoreCase) || r.MeterName.Contains(cm, StringComparison.OrdinalIgnoreCase)).ToList();
                    var cmDict = cmRecs.GroupBy(r => r.Timestamp).ToDictionary(g => g.Key, g => g.Sum(r => r.Usage_kWh));
                    var cardDef = ElectricityCardCatalog.FindItem(cm);
                    sList.Add(new
                    {
                        name = cardDef?.DisplayName ?? cm,
                        data = tsList.Select(t => cmDict.TryGetValue(t, out var v) ? v : 0m).ToList()
                    });
                }

                decimal targetAccumBaseline = accumCard.BaselineDaily;
                if (ViewMode == "Hourly" && targetAccumBaseline > 0)
                {
                    targetAccumBaseline = targetAccumBaseline / 24m;
                }

                ChartBaselineAverage = Math.Round(targetAccumBaseline, 1);

                var payload = new
                {
                    categories = catList,
                    series = sList,
                    unit = accumCard.Unit,
                    viewMode = ViewMode,
                    baselineAverage = ChartBaselineAverage,
                    manualBaseline = ManualBaseline
                };
                ChartDataJson = JsonSerializer.Serialize(payload);
                return;
            }

            var activeMeterNames = new HashSet<string>(Cards.Select(c => c.MeterName.Trim()), StringComparer.OrdinalIgnoreCase);
            var activeDisplayNames = new HashSet<string>(Cards.Select(c => c.CardTitle.Trim()), StringComparer.OrdinalIgnoreCase);

            var filteredRecs = Records.Where(r =>
                activeMeterNames.Contains(r.MeterName.Trim()) ||
                activeDisplayNames.Contains(r.MeterName.Trim())
            ).ToList();

            if (!filteredRecs.Any())
            {
                filteredRecs = Records;
            }

            var timestamps = filteredRecs.Select(r => r.Timestamp).Distinct().OrderBy(t => t).ToList();
            var categories = timestamps.Select(t => ViewMode == "Hourly" ? t.ToString("dd MMM HH:mm") : t.ToString("dd MMM yyyy")).ToList();

            var meterGroups = filteredRecs.GroupBy(r => r.MeterName.Trim(), StringComparer.OrdinalIgnoreCase).ToList();

            if (meterGroups.Count > 8 && string.IsNullOrEmpty(SelectedMeter))
            {
                meterGroups = meterGroups
                    .OrderByDescending(g => g.Sum(r => r.Usage_kWh))
                    .Take(8)
                    .ToList();
            }

            var seriesList = new List<object>();

            foreach (var mg in meterGroups)
            {
                var dict = mg.GroupBy(r => r.Timestamp).ToDictionary(g => g.Key, g => g.Sum(r => r.Usage_kWh));
                var data = new List<decimal>();
                foreach (var ts in timestamps)
                {
                    data.Add(dict.TryGetValue(ts, out var val) ? val : 0m);
                }

                var cardItem = ElectricityCardCatalog.FindItem(mg.Key);
                string seriesName = cardItem?.DisplayName ?? ElectricityCatalog.ResolveMeter(mg.Key).CardTitle;
                if (!string.IsNullOrEmpty(cardItem?.Floor))
                {
                    seriesName += $" ({cardItem.Floor})";
                }

                seriesList.Add(new
                {
                    name = seriesName,
                    data = data
                });
            }

            decimal targetBaselineAvg = 0m;
            if (!string.IsNullOrEmpty(SelectedMeter))
            {
                var selCard = Cards.FirstOrDefault(c => c.MeterName.Equals(SelectedMeter, StringComparison.OrdinalIgnoreCase) || c.CardTitle.Equals(SelectedMeter, StringComparison.OrdinalIgnoreCase));
                targetBaselineAvg = selCard?.BaselineDaily ?? 0m;
            }
            else
            {

                var visibleMeterNames = new HashSet<string>(meterGroups.Select(g => g.Key), StringComparer.OrdinalIgnoreCase);
                var visibleBaselines = Cards
                    .Where(c => (visibleMeterNames.Contains(c.MeterName) || visibleMeterNames.Contains(c.CardTitle)) && c.BaselineDaily > 0)
                    .Select(c => c.BaselineDaily)
                    .ToList();

                if (visibleBaselines.Count > 0)
                {
                    targetBaselineAvg = visibleBaselines.Average();
                }
                else
                {
                    var activeBaselines = Cards.Where(c => c.Unit == "kWh" && c.BaselineDaily > 0).Select(c => c.BaselineDaily).ToList();
                    targetBaselineAvg = activeBaselines.Count > 0 ? activeBaselines.Average() : 0m;
                }
            }

            if (ViewMode == "Hourly" && targetBaselineAvg > 0)
            {
                targetBaselineAvg = targetBaselineAvg / 24m;
            }

            ChartBaselineAverage = Math.Round(targetBaselineAvg, 1);

            var chartPayload = new
            {
                categories = categories,
                series = seriesList,
                unit = Cards.FirstOrDefault()?.Unit ?? "kWh",
                viewMode = ViewMode,
                baselineAverage = ChartBaselineAverage,
                manualBaseline = ManualBaseline
            };

            ChartDataJson = JsonSerializer.Serialize(chartPayload);
        }

        private static decimal ResolveMeterBaselineDaily(ElectricityCardFlatItem def, Dictionary<string, decimal> baselineAvgByMeter)
        {
            if (baselineAvgByMeter.Count == 0)
                return 0m;

            if (def.IsAccumulated && def.ConstituentMeters.Any())
            {
                decimal total = 0m;
                var matchedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var cm in def.ConstituentMeters)
                {
                    var cmTrim = cm.Trim();
                    if (baselineAvgByMeter.TryGetValue(cmTrim, out var exactVal) && matchedKeys.Add(cmTrim))
                    {
                        total += exactVal;
                        continue;
                    }

                    foreach (var kvp in baselineAvgByMeter)
                    {
                        if (kvp.Key.Contains(cmTrim, StringComparison.OrdinalIgnoreCase) && matchedKeys.Add(kvp.Key))
                        {
                            total += kvp.Value;
                        }
                    }
                }
                return total;
            }

            string cleanMeter = def.MeterName.Trim();
            string cleanDisplay = def.DisplayName.Trim();

            if (baselineAvgByMeter.TryGetValue(cleanMeter, out var val))
                return val;

            if (baselineAvgByMeter.TryGetValue(cleanDisplay, out val))
                return val;

            var partial = baselineAvgByMeter.FirstOrDefault(kvp =>
                kvp.Key.Contains(cleanDisplay, StringComparison.OrdinalIgnoreCase) ||
                cleanDisplay.Contains(kvp.Key, StringComparison.OrdinalIgnoreCase));

            return partial.Key != null ? partial.Value : 0m;
        }

        private async Task<(List<KwhRecord> Records, Dictionary<string, decimal> Baselines, DateTime Start, DateTime End, string Mode)> FetchExportDataAsync(
            DateTime? exportStartDate,
            DateTime? exportEndDate,
            string? exportViewMode,
            string? exportBuilding,
            string? exportFloor,
            string? exportMeter)
        {
            var start = (exportStartDate ?? StartDate).Date;
            var end = (exportEndDate ?? EndDate).Date;
            if (start > end)
            {
                (start, end) = (end, start);
            }

            var mode = string.Equals(exportViewMode, "Hourly", StringComparison.OrdinalIgnoreCase) ? "Hourly" : "Daily";
            var actualEnd = mode == "Hourly" ? end.AddDays(1).AddSeconds(-1) : end;

            var meterDef = !string.IsNullOrEmpty(exportMeter) ? ElectricityCardCatalog.FindItem(exportMeter) : null;
            string? queryMeter = meterDef?.IsAccumulated == true ? null : exportMeter;

            List<KwhRecord> exportRecords;
            bool usedPreview = false;
            try
            {
                exportRecords = mode == "Hourly"
                    ? await _kwhRepo.GetHourlyDataAsync(start, actualEnd, queryMeter)
                    : await _kwhRepo.GetDailyDataAsync(start, actualEnd, queryMeter);
            }
            catch
            {
                exportRecords = new List<KwhRecord>();
            }

            if (exportRecords == null || exportRecords.Count == 0)
            {
                usedPreview = true;
                exportRecords = KwhRepository.GeneratePreviewData(start, actualEnd, mode);
            }

            if (meterDef?.IsAccumulated == true && meterDef.ConstituentMeters.Any())
            {
                var constMeters = new HashSet<string>(meterDef.ConstituentMeters, StringComparer.OrdinalIgnoreCase);
                var constDisplays = new HashSet<string>(meterDef.ConstituentDisplayNames, StringComparer.OrdinalIgnoreCase);
                exportRecords = exportRecords.Where(r =>
                    constMeters.Contains(r.MeterName.Trim()) ||
                    constDisplays.Contains(r.MeterName.Trim()) ||
                    constMeters.Any(cm => r.MeterName.Contains(cm, StringComparison.OrdinalIgnoreCase))
                ).ToList();
            }
            else if (!string.IsNullOrEmpty(exportMeter) && usedPreview)
            {
                exportRecords = exportRecords.Where(r =>
                    r.MeterName.Trim().Equals(exportMeter.Trim(), StringComparison.OrdinalIgnoreCase) ||
                    (meterDef != null && r.MeterName.Trim().Equals(meterDef.DisplayName.Trim(), StringComparison.OrdinalIgnoreCase))
                ).ToList();
            }

            if (!string.IsNullOrEmpty(exportBuilding) || !string.IsNullOrEmpty(exportFloor))
            {
                exportRecords = exportRecords.Where(r =>
                {
                    var cardItem = ElectricityCardCatalog.FindItem(r.MeterName);
                    var bldg = cardItem?.Building ?? ElectricityCatalog.ResolveMeter(r.MeterName).Building;
                    var flr = cardItem?.Floor ?? ElectricityCatalog.ResolveMeter(r.MeterName).Floor;

                    bool matchBldg = string.IsNullOrEmpty(exportBuilding) || string.Equals(bldg, exportBuilding, StringComparison.OrdinalIgnoreCase);
                    bool matchFlr = string.IsNullOrEmpty(exportFloor) || string.Equals(flr, exportFloor, StringComparison.OrdinalIgnoreCase);
                    return matchBldg && matchFlr;
                }).ToList();
            }

            Dictionary<string, decimal> baselines;
            try
            {
                baselines = await _kwhRepo.GetBaselineDailyAveragesAsync(Baseline2026Start, Baseline2026End);
            }
            catch
            {
                baselines = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            }

            if (usedPreview && baselines.Count == 0)
            {
                baselines = KwhRepository.GeneratePreviewBaselineAverages();
            }

            return (exportRecords, baselines, start, end, mode);
        }

        public async Task<IActionResult> OnGetExportExcelAsync(
            DateTime? exportStartDate,
            DateTime? exportEndDate,
            string? exportViewMode,
            string? exportBuilding,
            string? exportFloor,
            string? exportMeter,
            decimal? exportManualBaseline)
        {
            var (exportRecords, baselines, start, end, mode) = await FetchExportDataAsync(
                exportStartDate, exportEndDate, exportViewMode, exportBuilding, exportFloor, exportMeter);

            int daysCount = Math.Max(1, (int)(end.Date - start.Date).TotalDays + 1);
            var orderedRecords = exportRecords.OrderBy(r => r.Timestamp).ThenBy(r => r.MeterName).ToList();

            using var workbook = new XLWorkbook();

            var wsData = workbook.Worksheets.Add("Consumption Data");

            wsData.Cell(1, 1).Value = $"Electricity Consumption Report ({start:dd MMM yyyy} – {end:dd MMM yyyy})";
            wsData.Cell(1, 1).Style.Font.Bold = true;
            wsData.Cell(1, 1).Style.Font.FontSize = 14;
            wsData.Cell(1, 1).Style.Font.FontColor = XLColor.FromHtml("#0f172a");

            string manualInfo = exportManualBaseline.HasValue && exportManualBaseline.Value > 0
                ? $" | Manual Baseline: {exportManualBaseline.Value:N1}"
                : "";
            wsData.Cell(2, 1).Value = $"Mode: {mode} | Building: {(string.IsNullOrEmpty(exportBuilding) ? "All" : exportBuilding)} | Floor: {(string.IsNullOrEmpty(exportFloor) ? "All" : exportFloor)} | Meter: {(string.IsNullOrEmpty(exportMeter) ? "All" : exportMeter)} | Baseline: Jan–Jun 2026 Avg{manualInfo}";
            wsData.Cell(2, 1).Style.Font.FontSize = 10;
            wsData.Cell(2, 1).Style.Font.FontColor = XLColor.FromHtml("#475569");

            string[] dataHeaders =
            {
                "Log Timestamp", "Log Date", "Log Time", "Building", "Floor / Section",
                "Distribution Board", "Meter Name", "Consumption", "Unit",
                "Baseline Jan-Jun 2026 (Daily Avg)", "View Mode"
            };

            for (int c = 0; c < dataHeaders.Length; c++)
            {
                var cell = wsData.Cell(4, c + 1);
                cell.Value = dataHeaders[c];
                cell.Style.Font.Bold = true;
                cell.Style.Font.FontColor = XLColor.White;
                cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#1e293b");
                cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                cell.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            }

            int row = 5;
            foreach (var rec in orderedRecords)
            {
                var cardItem = ElectricityCardCatalog.FindItem(rec.MeterName);
                var resolved = ElectricityCatalog.ResolveMeter(rec.MeterName);

                string bldg = cardItem?.Building ?? resolved.Building;
                string flr = cardItem?.Floor ?? resolved.Floor;
                string displayName = cardItem?.DisplayName ?? resolved.CardTitle;
                string unit = cardItem?.Unit ?? resolved.Unit ?? "kWh";
                decimal baseDaily = cardItem != null
                    ? ResolveMeterBaselineDaily(cardItem, baselines)
                    : (baselines.TryGetValue(rec.MeterName.Trim(), out var bv) ? bv : 0m);

                wsData.Cell(row, 1).Value = rec.Timestamp;
                wsData.Cell(row, 1).Style.DateFormat.Format = "yyyy-MM-dd HH:mm:ss";
                wsData.Cell(row, 2).Value = rec.Timestamp.Date;
                wsData.Cell(row, 2).Style.DateFormat.Format = "yyyy-MM-dd";
                wsData.Cell(row, 3).Value = rec.Timestamp.ToString("HH:mm");
                wsData.Cell(row, 4).Value = bldg;
                wsData.Cell(row, 5).Value = flr;
                wsData.Cell(row, 6).Value = displayName;
                wsData.Cell(row, 7).Value = rec.MeterName;
                wsData.Cell(row, 8).Value = rec.Usage_kWh;
                wsData.Cell(row, 8).Style.NumberFormat.Format = "#,##0.00";
                wsData.Cell(row, 9).Value = unit;
                wsData.Cell(row, 10).Value = Math.Round(baseDaily, 2);
                wsData.Cell(row, 10).Style.NumberFormat.Format = "#,##0.00";
                wsData.Cell(row, 11).Value = mode;
                row++;
            }

            if (row > 5)
            {
                wsData.Range(4, 1, row - 1, dataHeaders.Length).SetAutoFilter();
            }
            wsData.SheetView.FreezeRows(4);
            wsData.Columns(1, dataHeaders.Length).AdjustToContents(1, 45);

            var wsSum = workbook.Worksheets.Add("Summary & Baseline");

            wsSum.Cell(1, 1).Value = $"Electricity Consumption Summary vs H1 2026 Baseline (Jan–Jun 2026)";
            wsSum.Cell(1, 1).Style.Font.Bold = true;
            wsSum.Cell(1, 1).Style.Font.FontSize = 14;
            wsSum.Cell(1, 1).Style.Font.FontColor = XLColor.FromHtml("#0f172a");

            wsSum.Cell(2, 1).Value = $"Export Range: {start:dd MMM yyyy} – {end:dd MMM yyyy} ({daysCount} day(s)) | Baseline Reference: 01 Jan 2026 – 30 Jun 2026 Average{manualInfo}";
            wsSum.Cell(2, 1).Style.Font.FontSize = 10;
            wsSum.Cell(2, 1).Style.Font.FontColor = XLColor.FromHtml("#475569");

            string[] sumHeaders =
            {
                "Building", "Floor / Section", "Distribution Board", "Meter Name", "Unit",
                "Total Consumption", "Daily Avg (Selected Range)", "Baseline Avg (Jan-Jun 2026)",
                "Variance vs Baseline (%)", "Manual Baseline", "Records Count"
            };

            for (int c = 0; c < sumHeaders.Length; c++)
            {
                var cell = wsSum.Cell(4, c + 1);
                cell.Value = sumHeaders[c];
                cell.Style.Font.Bold = true;
                cell.Style.Font.FontColor = XLColor.White;
                cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#065f46");
                cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                cell.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            }

            var grouped = orderedRecords
                .GroupBy(r => r.MeterName.Trim(), StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(g => g.Sum(x => x.Usage_kWh))
                .ToList();

            int sumRow = 5;
            decimal grandTotal = 0m;
            decimal grandBaselineDaily = 0m;

            foreach (var grp in grouped)
            {
                var cardItem = ElectricityCardCatalog.FindItem(grp.Key);
                var resolved = ElectricityCatalog.ResolveMeter(grp.Key);

                string bldg = cardItem?.Building ?? resolved.Building;
                string flr = cardItem?.Floor ?? resolved.Floor;
                string displayName = cardItem?.DisplayName ?? resolved.CardTitle;
                string unit = cardItem?.Unit ?? resolved.Unit ?? "kWh";

                decimal totalUsage = grp.Sum(x => x.Usage_kWh);
                decimal avgDaily = totalUsage / daysCount;
                decimal baseDaily = cardItem != null
                    ? ResolveMeterBaselineDaily(cardItem, baselines)
                    : (baselines.TryGetValue(grp.Key, out var bv) ? bv : 0m);
                decimal varPct = baseDaily > 0 ? Math.Round(((avgDaily - baseDaily) / baseDaily) * 100m, 1) : 0m;

                if (unit == "kWh")
                {
                    grandTotal += totalUsage;
                    grandBaselineDaily += baseDaily;
                }

                wsSum.Cell(sumRow, 1).Value = bldg;
                wsSum.Cell(sumRow, 2).Value = flr;
                wsSum.Cell(sumRow, 3).Value = displayName;
                wsSum.Cell(sumRow, 4).Value = grp.Key;
                wsSum.Cell(sumRow, 5).Value = unit;
                wsSum.Cell(sumRow, 6).Value = Math.Round(totalUsage, 2);
                wsSum.Cell(sumRow, 6).Style.NumberFormat.Format = "#,##0.00";
                wsSum.Cell(sumRow, 7).Value = Math.Round(avgDaily, 2);
                wsSum.Cell(sumRow, 7).Style.NumberFormat.Format = "#,##0.00";
                wsSum.Cell(sumRow, 8).Value = Math.Round(baseDaily, 2);
                wsSum.Cell(sumRow, 8).Style.NumberFormat.Format = "#,##0.00";
                wsSum.Cell(sumRow, 9).Value = baseDaily > 0 ? varPct / 100m : 0m;
                wsSum.Cell(sumRow, 9).Style.NumberFormat.Format = "+0.0%;-0.0%;0.0%";
                if (baseDaily > 0)
                {
                    wsSum.Cell(sumRow, 9).Style.Font.Bold = true;
                    wsSum.Cell(sumRow, 9).Style.Font.FontColor = varPct > 0
                        ? XLColor.FromHtml("#dc2626")
                        : XLColor.FromHtml("#059669");
                }
                if (exportManualBaseline.HasValue && exportManualBaseline.Value > 0)
                {
                    wsSum.Cell(sumRow, 10).Value = Math.Round(exportManualBaseline.Value, 2);
                    wsSum.Cell(sumRow, 10).Style.NumberFormat.Format = "#,##0.00";
                }
                else
                {
                    wsSum.Cell(sumRow, 10).Value = "-";
                    wsSum.Cell(sumRow, 10).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                }
                wsSum.Cell(sumRow, 11).Value = grp.Count();
                wsSum.Cell(sumRow, 11).Style.NumberFormat.Format = "#,##0";
                sumRow++;
            }

            if (sumRow > 5)
            {
                decimal grandAvgDaily = grandTotal / daysCount;
                decimal grandVarPct = grandBaselineDaily > 0
                    ? Math.Round(((grandAvgDaily - grandBaselineDaily) / grandBaselineDaily) * 100m, 1)
                    : 0m;

                wsSum.Cell(sumRow, 1).Value = "TOTAL (kWh Meters)";
                wsSum.Cell(sumRow, 6).Value = Math.Round(grandTotal, 2);
                wsSum.Cell(sumRow, 6).Style.NumberFormat.Format = "#,##0.00";
                wsSum.Cell(sumRow, 7).Value = Math.Round(grandAvgDaily, 2);
                wsSum.Cell(sumRow, 7).Style.NumberFormat.Format = "#,##0.00";
                wsSum.Cell(sumRow, 8).Value = Math.Round(grandBaselineDaily, 2);
                wsSum.Cell(sumRow, 8).Style.NumberFormat.Format = "#,##0.00";
                wsSum.Cell(sumRow, 9).Value = grandBaselineDaily > 0 ? grandVarPct / 100m : 0m;
                wsSum.Cell(sumRow, 9).Style.NumberFormat.Format = "+0.0%;-0.0%;0.0%";
                wsSum.Cell(sumRow, 11).Value = orderedRecords.Count;
                wsSum.Cell(sumRow, 11).Style.NumberFormat.Format = "#,##0";

                var totalRange = wsSum.Range(sumRow, 1, sumRow, sumHeaders.Length);
                totalRange.Style.Font.Bold = true;
                totalRange.Style.Fill.BackgroundColor = XLColor.FromHtml("#f1f5f9");
                totalRange.Style.Border.TopBorder = XLBorderStyleValues.Medium;
                totalRange.Style.Border.BottomBorder = XLBorderStyleValues.Double;

                wsSum.Range(4, 1, sumRow - 1, sumHeaders.Length).SetAutoFilter();
            }

            wsSum.SheetView.FreezeRows(4);
            wsSum.Columns(1, sumHeaders.Length).AdjustToContents(1, 45);

            using var stream = new MemoryStream();
            workbook.SaveAs(stream);
            string fileName = $"Electricity_Consumption_{start:yyyyMMdd}_to_{end:yyyyMMdd}_{mode}.xlsx";
            return File(
                stream.ToArray(),
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                fileName);
        }

        public async Task<IActionResult> OnGetExportCsvAsync(
            DateTime? exportStartDate,
            DateTime? exportEndDate,
            string? exportViewMode,
            string? exportBuilding,
            string? exportFloor,
            string? exportMeter)
        {
            var (exportRecords, baselines, start, end, mode) = await FetchExportDataAsync(
                exportStartDate, exportEndDate, exportViewMode, exportBuilding, exportFloor, exportMeter);

            var sb = new StringBuilder();
            sb.AppendLine("LogTimestamp,LogDate,LogTime,Building,Floor,DistributionBoard,MeterName,Consumption_kWh,Unit,Baseline_JanJun2026_DailyAvg,ViewMode");

            foreach (var rec in exportRecords.OrderBy(r => r.Timestamp).ThenBy(r => r.MeterName))
            {
                var cardItem = ElectricityCardCatalog.FindItem(rec.MeterName);
                var resolved = ElectricityCatalog.ResolveMeter(rec.MeterName);

                string bldg = cardItem?.Building ?? resolved.Building;
                string flr = cardItem?.Floor ?? resolved.Floor;
                string displayName = cardItem?.DisplayName ?? resolved.CardTitle;
                string unit = cardItem?.Unit ?? resolved.Unit ?? "kWh";
                decimal baseDaily = cardItem != null
                    ? ResolveMeterBaselineDaily(cardItem, baselines)
                    : (baselines.TryGetValue(rec.MeterName.Trim(), out var bv) ? bv : 0m);

                sb.AppendLine(string.Format(
                    CultureInfo.InvariantCulture,
                    "\"{0:yyyy-MM-dd HH:mm:ss}\",\"{0:yyyy-MM-dd}\",\"{0:HH:mm}\",\"{1}\",\"{2}\",\"{3}\",\"{4}\",{5:F4},\"{6}\",{7:F2},\"{8}\"",
                    rec.Timestamp,
                    CsvUtility.Escape(bldg),
                    CsvUtility.Escape(flr),
                    CsvUtility.Escape(displayName),
                    CsvUtility.Escape(rec.MeterName),
                    rec.Usage_kWh,
                    CsvUtility.Escape(unit),
                    baseDaily,
                    mode
                ));
            }

            var fileBytes = CsvUtility.ToUtf8BomBytes(sb.ToString());
            string fileName = $"Electricity_Consumption_{start:yyyyMMdd}_to_{end:yyyyMMdd}_{mode}.csv";
            return File(fileBytes, "text/csv", fileName);
        }
    }
}
