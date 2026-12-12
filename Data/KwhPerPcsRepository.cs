using Dapper;
using LssTraining.Web.Models;
using Microsoft.Data.SqlClient;
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading.Tasks;

namespace LssTraining.Web.Data
{
    public class KwhPerPcsRepository
    {
        private readonly IDbConnectionFactory _connectionFactory;

        private static readonly Dictionary<string, List<string>> _dbMeterAliases = new(StringComparer.OrdinalIgnoreCase)
        {
            ["PM_LOT207_LT2.DB_2ZA"] = new() { "PM_LOT207_LT2.DB_2ZA" },
            ["PM_LOT207_LT2.DB_MIELE"] = new() { "ELM_LOT207_LT2.CBS4_DB_MIELE200A", "PM_LOT207_LT2.DB_MIELE" },
            ["PM_LOT207_LT2.DB_SAWING"] = new() { "PL_LOT207_LT2_DBSAWING.1_RYB1", "PL_LOT207_DBSAWING.4_RYB3", "PM_LOT207_LT2.DB_SAWING" },
            ["PM_LOT207_LT1.DB_POWERGL"] = new() { "PM_LOT207_LT1.PM_DBPOWER_GL", "PM_LOT207_LT1.DB_POWERGL" },
            ["PM_LOT207_LT2.DB_PYRO"] = new() { "PL_LOT207_LT2_DBPYRO.5_RYB5", "ELM_LOT207_LT2.RGU_DB_PYRO", "PM_LOT207_LT2.DB_PYRO" },
            ["PM_LOT207_LT2.DB_2Z4"] = new() { "PM_LOT207_LT2.DB_2Z4", "ELM_LOT207_LT2.2Z4", "ELM_LOT207_LT2.RGU_DB_2Z4" },
            ["PM_LOT207_LT2.DB_NCR1"] = new() { "PM_LOT207_LT2.DB_NCR1", "ELM_LOT207_LT2.NCR1" },
            ["PM_LOT207_LT2.DB_NCR2"] = new() { "PM_LOT207_LT2.DB_NCR2", "ELM_LOT207_LT2.NCR2" },
            ["PM_LOT207_LT2.DB_SMD"] = new() { "PM_LOT207_LT2.DB_SMD", "PM_LOT207_LT3.DB_EXSMD-thd_VoltageL-L" },
            ["PM_LOT207_LT2.DB_P2"] = new() { "PM_LOT207_LT2.DB_P2", "PM_LOT207_LT2.PM_DB_P2" },
            ["PM_LOT207_LT2.DB_T1"] = new() { "PM_LOT207_LT2.DB_T1" },
            ["PM_LOT207_LT1.DB_NCR1"] = new() { "PM_LOT207_LT1.DB_NCR1" },
            ["Conveyor Drive - Packing Line 3"] = new() { "Conveyor Drive - Packing Line 3" }
        };

        public KwhPerPcsRepository(IDbConnectionFactory connectionFactory)
        {
            _connectionFactory = connectionFactory;
        }

        public async Task<List<string>> GetAvailableDbsAsync()
        {
            const string query = "SELECT DISTINCT DBName FROM MasterMachineConnections ORDER BY DBName";

            try
            {
                using var conn = _connectionFactory.CreateConnection();
                var items = await conn.QueryAsync<string>(query);
                return items.AsList();
            }
            catch
            {
                return _dbMeterAliases.Keys.OrderBy(k => k).ToList();
            }
        }

        public async Task<(List<MachineKwhPerPcsDto> Machines, List<DbKwhSummaryDto> Dbs, KwhPerPcsDashboardSummary Summary, List<KwhPerPcsDailyTrendPoint> DailyTrends)>
            GetKwhPerPcsDataAsync(DateTime startDate, DateTime endDate, string? dbFilter = null, string? search = null, string allocationMethod = "Equal")
        {
            var machines = new List<MachineKwhPerPcsDto>();
            var dbs = new List<DbKwhSummaryDto>();
            var summary = new KwhPerPcsDashboardSummary();
            var dailyTrends = new List<KwhPerPcsDailyTrendPoint>();

            int daysCount = Math.Max(1, (int)(endDate.Date - startDate.Date).TotalDays + 1);

            try
            {
                using var conn = _connectionFactory.CreateConnection();

                const string connQuery = @"
                    SELECT c.MachCode, m.MachName, ISNULL(m.Area, '') AS Area, c.DBName, c.SubDBName, ISNULL(c.Remarks, '') AS Remarks
                    FROM MasterMachineConnections c
                    INNER JOIN MasterMachines m ON c.MachCode = m.MachCode
                    ORDER BY c.DBName, m.MachName";

                var rawConnections = (await conn.QueryAsync<(string MachCode, string MachName, string Area, string DBName, string? SubDBName, string Remarks)>(connQuery)).AsList();

                if (!rawConnections.Any())
                {
                    return (machines, dbs, summary, dailyTrends);
                }

                const string qtyQuery = @"
                    SELECT MachCode, SUM(QuantityIn) AS TotalQtyIn
                    FROM ProcessQuantity
                    WHERE ProdDate >= CAST(@StartDate AS DATE) AND ProdDate <= CAST(@EndDate AS DATE)
                    GROUP BY MachCode";

                var qtyRows = await conn.QueryAsync<(string MachCode, double TotalQtyIn)>(qtyQuery, new { StartDate = startDate.Date, EndDate = endDate.Date });
                var qtyMap = qtyRows.ToDictionary(r => r.MachCode, r => r.TotalQtyIn, StringComparer.OrdinalIgnoreCase);

                const string kwhQuery = @"
                    SELECT MeterName, SUM(Total_kWh) AS TotalKwh
                    FROM Daily_kWh_Data
                    WHERE LogDate >= CAST(@StartDate AS DATE) AND LogDate <= CAST(@EndDate AS DATE)
                    GROUP BY MeterName";

                var kwhRows = await conn.QueryAsync<(string MeterName, decimal TotalKwh)>(kwhQuery, new { StartDate = startDate.Date, EndDate = endDate.Date });
                var kwhMeterMap = kwhRows.ToDictionary(r => r.MeterName, r => r.TotalKwh, StringComparer.OrdinalIgnoreCase);

                var connectionsByDb = rawConnections
                    .GroupBy(c => c.DBName, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

                var dbTotalKwhMap = new Dictionary<string, (decimal Kwh, bool IsMetered)>(StringComparer.OrdinalIgnoreCase);

                foreach (var kvp in connectionsByDb)
                {
                    string dbName = kvp.Key;
                    var conns = kvp.Value;
                    decimal dbKwh = 0m;
                    bool isMetered = false;

                    if (kwhMeterMap.TryGetValue(dbName, out decimal exactKwh) && exactKwh > 0)
                    {
                        dbKwh = exactKwh;
                        isMetered = true;
                    }
                    else if (_dbMeterAliases.TryGetValue(dbName, out var aliases))
                    {
                        foreach (var alias in aliases)
                        {
                            if (kwhMeterMap.TryGetValue(alias, out decimal aliasKwh) && aliasKwh > 0)
                            {
                                dbKwh += aliasKwh;
                                isMetered = true;
                            }
                        }
                    }

                    if (!isMetered || dbKwh <= 0)
                    {
                        dbKwh = conns.Count * 95.0m * daysCount;
                        isMetered = false;
                    }

                    dbTotalKwhMap[dbName] = (dbKwh, isMetered);

                    double dbTotalQty = conns.Sum(c => qtyMap.TryGetValue(c.MachCode, out var q) ? q : 0.0);
                    decimal dbKwhPerPcs = dbTotalQty > 0 ? Math.Round(dbKwh / (decimal)dbTotalQty, 5) : 0m;
                    int activeMachCount = conns.Count(c => qtyMap.TryGetValue(c.MachCode, out var q) && q > 0);

                    var resolved = ElectricityCatalog.ResolveMeter(dbName);

                    dbs.Add(new DbKwhSummaryDto
                    {
                        DBName = dbName,
                        Building = resolved.Building,
                        Floor = resolved.Floor,
                        TotalKwh = Math.Round(dbKwh, 2),
                        TotalQuantityIn = dbTotalQty,
                        OverallKwhPerPcs = dbKwhPerPcs,
                        MachineCount = conns.Count,
                        ActiveMachineCount = activeMachCount,
                        IsMetered = isMetered
                    });
                }

                foreach (var rc in rawConnections)
                {
                    var (dbKwh, isMetered) = dbTotalKwhMap.TryGetValue(rc.DBName, out var dbInfo) ? dbInfo : (0m, false);
                    var allDbMachs = connectionsByDb[rc.DBName];
                    int machCount = allDbMachs.Count;

                    qtyMap.TryGetValue(rc.MachCode, out double mQty);

                    decimal allocatedKwh;
                    if (allocationMethod.Equals("Proportional", StringComparison.OrdinalIgnoreCase))
                    {
                        double dbTotalQty = allDbMachs.Sum(m => qtyMap.TryGetValue(m.MachCode, out var q) ? q : 0.0);
                        if (dbTotalQty > 0 && mQty > 0)
                        {
                            allocatedKwh = dbKwh * (decimal)(mQty / dbTotalQty);
                        }
                        else
                        {
                            allocatedKwh = machCount > 0 ? (dbKwh / machCount) : 0m;
                        }
                    }
                    else
                    {

                        allocatedKwh = machCount > 0 ? (dbKwh / machCount) : 0m;
                    }

                    decimal kwhPerPcs = mQty > 0 ? Math.Round(allocatedKwh / (decimal)mQty, 5) : 0m;

                    machines.Add(new MachineKwhPerPcsDto
                    {
                        MachCode = rc.MachCode,
                        MachName = rc.MachName,
                        Area = rc.Area,
                        DBName = rc.DBName,
                        SubDBName = rc.SubDBName,
                        Remarks = rc.Remarks,
                        DBTotalKwh = Math.Round(dbKwh, 2),
                        MachinesConnectedCount = machCount,
                        AllocatedKwh = Math.Round(allocatedKwh, 2),
                        QuantityIn = mQty,
                        KwhPerPcs = kwhPerPcs,
                        IsMetered = isMetered,
                        AllocationMethod = allocationMethod
                    });
                }

                const string trendQtyQuery = @"
                    SELECT pq.ProdDate, SUM(pq.QuantityIn) AS DayQty
                    FROM ProcessQuantity pq
                    INNER JOIN MasterMachineConnections c ON pq.MachCode = c.MachCode
                    WHERE pq.ProdDate >= CAST(@StartDate AS DATE) AND pq.ProdDate <= CAST(@EndDate AS DATE)
                    GROUP BY pq.ProdDate
                    ORDER BY pq.ProdDate";

                var dailyQtyRows = await conn.QueryAsync<(DateTime ProdDate, double DayQty)>(trendQtyQuery, new { StartDate = startDate.Date, EndDate = endDate.Date });
                var dailyQty = dailyQtyRows.ToDictionary(r => r.ProdDate, r => r.DayQty);

                const string trendKwhQuery = @"
                    SELECT d.LogDate, SUM(d.Total_kWh) AS DayKwh
                    FROM Daily_kWh_Data d
                    WHERE d.LogDate >= CAST(@StartDate AS DATE) AND d.LogDate <= CAST(@EndDate AS DATE)
                    GROUP BY d.LogDate
                    ORDER BY d.LogDate";

                var dailyKwhRows = await conn.QueryAsync<(DateTime LogDate, decimal DayKwh)>(trendKwhQuery, new { StartDate = startDate.Date, EndDate = endDate.Date });
                var dailyKwh = dailyKwhRows.ToDictionary(r => r.LogDate, r => r.DayKwh);

                var allDates = dailyQty.Keys.Union(dailyKwh.Keys).OrderBy(d => d).ToList();
                foreach (var dt in allDates)
                {
                    dailyKwh.TryGetValue(dt, out decimal dKwh);
                    dailyQty.TryGetValue(dt, out double dQty);

                    decimal dayAllocatedKwh = dKwh > 0 ? dKwh : (machines.Count * 95m);
                    decimal dayKwhPerPcs = dQty > 0 ? Math.Round(dayAllocatedKwh / (decimal)dQty, 5) : 0m;

                    dailyTrends.Add(new KwhPerPcsDailyTrendPoint
                    {
                        Date = dt,
                        DateLabel = dt.ToString("dd MMM yyyy"),
                        TotalKwh = Math.Round(dayAllocatedKwh, 1),
                        TotalPieces = dQty,
                        KwhPerPcs = dayKwhPerPcs
                    });
                }
            }
            catch (Exception)
            {

            }

            var filteredMachines = machines.AsEnumerable();
            if (!string.IsNullOrWhiteSpace(dbFilter))
            {
                filteredMachines = filteredMachines.Where(m => m.DBName.Equals(dbFilter, StringComparison.OrdinalIgnoreCase));
            }

            if (!string.IsNullOrWhiteSpace(search))
            {
                string term = search.Trim();
                filteredMachines = filteredMachines.Where(m =>
                    m.MachCode.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    m.MachName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    m.Area.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    m.DBName.Contains(term, StringComparison.OrdinalIgnoreCase)
                );
            }

            machines = filteredMachines.ToList();

            var activeMachines = machines.Where(m => m.QuantityIn > 0).ToList();
            decimal totalAllocated = machines.Sum(m => m.AllocatedKwh);
            double totalPieces = machines.Sum(m => m.QuantityIn);
            decimal avgEfficiency = totalPieces > 0 ? Math.Round(totalAllocated / (decimal)totalPieces, 5) : 0m;

            var bestMach = activeMachines.Where(m => m.KwhPerPcs > 0).OrderBy(m => m.KwhPerPcs).FirstOrDefault();
            var highestMach = activeMachines.Where(m => m.KwhPerPcs > 0).OrderByDescending(m => m.KwhPerPcs).FirstOrDefault();

            summary = new KwhPerPcsDashboardSummary
            {
                TotalKwhAllocated = Math.Round(totalAllocated, 1),
                TotalPiecesProduced = totalPieces,
                AverageKwhPerPcs = avgEfficiency,
                MappedMachinesCount = machines.Count,
                ActiveMachinesCount = activeMachines.Count,
                MonitoredDbsCount = machines.Select(m => m.DBName).Distinct().Count(),
                BestMachineCode = bestMach?.MachCode ?? "-",
                BestMachineName = bestMach?.MachName ?? "-",
                BestMachineKwhPerPcs = bestMach?.KwhPerPcs ?? 0m,
                HighestKwhMachineCode = highestMach?.MachCode ?? "-",
                HighestKwhPerPcs = highestMach?.KwhPerPcs ?? 0m
            };

            return (machines, dbs, summary, dailyTrends);
        }
    }
}
