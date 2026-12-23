using Dapper;
using LssTraining.Web.Models;
using System.Data;
using System.Text.Json;

namespace LssTraining.Web.Data;

public class ShopfloorWipRepository
{
    private readonly IDbConnectionFactory _connectionFactory;

    private sealed record DeviceRoutingStepRow(string ProcCode, string ProcName, int Seq, string Area);
    private sealed record ProcMachineHealth(int Total, int Inpr, int Idle, int Byof, int Down);

    public ShopfloorWipRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<ShopfloorWipDashboardResult> GetLiveWipDashboardAsync(ShopfloorWipFilter filter)
    {
        var result = new ShopfloorWipDashboardResult
        {
            Filter = filter,
            EvaluatedAt = DateTime.Now
        };

        using var connection = _connectionFactory.CreateConnection();

        bool hasLiveWipTable = false;
        bool hasDeviceProcessTable = false;
        try
        {
            hasLiveWipTable = await connection.ExecuteScalarAsync<int>(
                "SELECT COUNT(1) FROM sys.tables WHERE name = 'CI_LiveWIP' AND schema_id = SCHEMA_ID('dbo')") > 0;
            hasDeviceProcessTable = await connection.ExecuteScalarAsync<int>(
                "SELECT COUNT(1) FROM sys.tables WHERE name = 'CI_DeviceProcess' AND schema_id = SCHEMA_ID('dbo')") > 0;
        }
        catch { }

        List<ShopfloorWipLotItem> lots = new();
        Dictionary<string, ProcMachineHealth> machineHealthByProc = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, int> canonicalSeqByProc = new(StringComparer.OrdinalIgnoreCase);
        List<DeviceRoutingStepRow> selectedDeviceRouting = new();

        // Live machine health (INPR/IDLE/BYOF/DOWN) per process
        try
        {
            bool hasMachStatusCol = await connection.ExecuteScalarAsync<int>(
                "SELECT CASE WHEN COL_LENGTH('dbo.MasterMachines', 'MachStatus') IS NOT NULL THEN 1 ELSE 0 END") == 1;

            if (hasMachStatusCol)
            {
                var machRows = await connection.QueryAsync<(string ProcCode, int Total, int Inpr, int Idle, int Byof, int Down)>(@"
                    SELECT
                        LTRIM(RTRIM(mp.ProcCode)) AS ProcCode,
                        COUNT(DISTINCT mp.MachCode) AS Total,
                        COUNT(DISTINCT CASE WHEN UPPER(LTRIM(RTRIM(ISNULL(m.MachStatus, '')))) = 'INPR' THEN mp.MachCode END) AS Inpr,
                        COUNT(DISTINCT CASE WHEN UPPER(LTRIM(RTRIM(ISNULL(m.MachStatus, '')))) = 'IDLE' THEN mp.MachCode END) AS Idle,
                        COUNT(DISTINCT CASE WHEN UPPER(LTRIM(RTRIM(ISNULL(m.MachStatus, '')))) = 'BYOF' THEN mp.MachCode END) AS Byof,
                        COUNT(DISTINCT CASE WHEN UPPER(LTRIM(RTRIM(ISNULL(m.MachStatus, '')))) = 'DOWN' THEN mp.MachCode END) AS Down
                    FROM CI_MachinesProcess mp
                    LEFT JOIN MasterMachines m ON LTRIM(RTRIM(mp.MachCode)) = LTRIM(RTRIM(m.MachCode))
                    WHERE ISNULL(LTRIM(RTRIM(mp.ProcCode)), '') <> ''
                    GROUP BY LTRIM(RTRIM(mp.ProcCode))");
                foreach (var mr in machRows)
                {
                    machineHealthByProc[mr.ProcCode] = new ProcMachineHealth(mr.Total, mr.Inpr, mr.Idle, mr.Byof, mr.Down);
                }
            }
            else
            {
                var machRows = await connection.QueryAsync<(string ProcCode, int Cnt)>(@"
                    SELECT LTRIM(RTRIM(ProcCode)) AS ProcCode, COUNT(DISTINCT MachCode) AS Cnt
                    FROM CI_MachinesProcess
                    WHERE ISNULL(LTRIM(RTRIM(ProcCode)), '') <> ''
                    GROUP BY LTRIM(RTRIM(ProcCode))");
                foreach (var mr in machRows)
                {
                    machineHealthByProc[mr.ProcCode] = new ProcMachineHealth(mr.Cnt, 0, 0, 0, 0);
                }
            }
        }
        catch { }

        // Official per-device process routing sequence from CI_DeviceProcess
        if (hasDeviceProcessTable)
        {
            try
            {

                var seqRows = await connection.QueryAsync<(string ProcCode, int AvgSeq)>(@"
                    SELECT LTRIM(RTRIM(ProcCode)) AS ProcCode,
                           CAST(ROUND(AVG(CAST(Seq AS FLOAT)), 0) AS INT) AS AvgSeq
                    FROM dbo.CI_DeviceProcess
                    WHERE ISNULL(LTRIM(RTRIM(ProcCode)), '') <> ''
                    GROUP BY LTRIM(RTRIM(ProcCode))");
                foreach (var sr in seqRows)
                {
                    canonicalSeqByProc[sr.ProcCode] = sr.AvgSeq;
                }

                if (!string.IsNullOrWhiteSpace(filter.DeviceCode))
                {
                    selectedDeviceRouting = (await connection.QueryAsync<DeviceRoutingStepRow>(@"
                        SELECT
                            LTRIM(RTRIM(dp.ProcCode)) AS ProcCode,
                            COALESCE(NULLIF(LTRIM(RTRIM(pr.ProcName)), ''), LTRIM(RTRIM(dp.ProcCode))) AS ProcName,
                            dp.Seq,
                            COALESCE(NULLIF(LTRIM(RTRIM(pr.Area)), ''), 'PROD') AS Area
                        FROM dbo.CI_DeviceProcess dp
                        LEFT JOIN dbo.CI_Process pr ON LTRIM(RTRIM(dp.ProcCode)) = LTRIM(RTRIM(pr.ProcCode))
                        WHERE LTRIM(RTRIM(dp.DeviceCode)) = @DeviceCode
                        ORDER BY dp.Seq ASC",
                        new { DeviceCode = filter.DeviceCode.Trim() })).ToList();
                }
            }
            catch { }
        }

        // Active WIP query from CI_LiveWIP (TRIN/TROT/HOLD, excluding FNSH)
        if (hasLiveWipTable)
        {
            try
            {
                result.LastSyncDate = await connection.ExecuteScalarAsync<DateTime?>(
                    "SELECT MAX(LastSyncDate) FROM [dbo].[CI_LiveWIP]");

                bool hasDivFilter = !string.IsNullOrWhiteSpace(filter.Division)
                    && !string.Equals(filter.Division, "All", StringComparison.OrdinalIgnoreCase);

                var devParams = new DynamicParameters();
                var devWhere = new List<string>
                {
                    "WipQty > 0",
                    "ISNULL(LTRIM(RTRIM(DeviceCode)), '') <> ''",
                    "UPPER(LTRIM(RTRIM(ISNULL(EffectiveProcess, '')))) NOT IN ('', 'FNSH', 'FINISH', 'FG')"
                };
                if (hasDivFilter)
                {
                    devWhere.Add("UPPER(LTRIM(RTRIM(Division))) = UPPER(@Division)");
                    devParams.Add("@Division", filter.Division.Trim());
                }

                var devList = (await connection.QueryAsync<string>(
                    $"SELECT DISTINCT LTRIM(RTRIM(DeviceCode)) FROM [dbo].[CI_LiveWIP] WHERE {string.Join(" AND ", devWhere)} ORDER BY LTRIM(RTRIM(DeviceCode))",
                    devParams)).ToList();

                if (devList.Count == 0 && !result.LastSyncDate.HasValue && hasDeviceProcessTable)
                {
                    devList = (await connection.QueryAsync<string>(
                        "SELECT DISTINCT LTRIM(RTRIM(DeviceCode)) FROM dbo.CI_DeviceProcess WHERE ISNULL(LTRIM(RTRIM(DeviceCode)), '') <> '' ORDER BY LTRIM(RTRIM(DeviceCode))")).ToList();
                }
                result.AvailableDevices = devList;

                // Clear selected DeviceCode if it does not belong to the chosen Division
                if (!string.IsNullOrWhiteSpace(filter.DeviceCode)
                    && devList.Count > 0
                    && !devList.Contains(filter.DeviceCode.Trim(), StringComparer.OrdinalIgnoreCase))
                {
                    filter.DeviceCode = null;
                    selectedDeviceRouting.Clear();
                }

                var p = new DynamicParameters();
                var whereClauses = new List<string>
                {
                    "w.WipQty > 0",
                    "UPPER(LTRIM(RTRIM(ISNULL(w.EffectiveProcess, '')))) NOT IN ('', 'FNSH', 'FINISH', 'FG')"
                };

                if (hasDivFilter)
                {
                    whereClauses.Add("UPPER(LTRIM(RTRIM(w.Division))) = UPPER(@Division)");
                    p.Add("@Division", filter.Division.Trim());
                }

                if (!string.IsNullOrWhiteSpace(filter.DeviceCode))
                {
                    whereClauses.Add("LTRIM(RTRIM(w.DeviceCode)) = @DeviceCode");
                    p.Add("@DeviceCode", filter.DeviceCode.Trim());
                }

                if (!string.IsNullOrWhiteSpace(filter.StatusFilter) && !string.Equals(filter.StatusFilter, "All", StringComparison.OrdinalIgnoreCase))
                {
                    whereClauses.Add("w.TransStatus = @Status");
                    p.Add("@Status", filter.StatusFilter.Trim().ToUpperInvariant());
                }

                if (!string.IsNullOrWhiteSpace(filter.SearchTerm))
                {
                    whereClauses.Add("(w.PONumber LIKE @Term OR w.SerialPaperNo LIKE @Term OR w.DeviceCode LIKE @Term OR w.EffectiveProcess LIKE @Term OR w.EffectiveProcName LIKE @Term)");
                    p.Add("@Term", $"%{filter.SearchTerm.Trim()}%");
                }

                string dpJoin = hasDeviceProcessTable
                    ? @"LEFT JOIN [dbo].[CI_DeviceProcess] dp
                            ON LTRIM(RTRIM(w.DeviceCode)) = LTRIM(RTRIM(dp.DeviceCode))
                            AND LTRIM(RTRIM(w.EffectiveProcess)) = LTRIM(RTRIM(dp.ProcCode))"
                    : "";
                string seqExpr = hasDeviceProcessTable
                    ? "COALESCE(dp.Seq, NULLIF(w.EffectiveProcSeq, 0), pr.ProcSeq, 999)"
                    : "COALESCE(NULLIF(w.EffectiveProcSeq, 0), pr.ProcSeq, 999)";

                string sql = $@"
                    SELECT
                        w.Division,
                        LTRIM(RTRIM(w.DeviceCode)) AS DeviceCode,
                        ISNULL(p.DeviceName, w.DeviceCode) AS DeviceName,
                        w.PONumber,
                        w.SerialPaperNo,
                        CAST(w.WipQty AS DECIMAL(18,2)) AS WipQty,
                        CAST(w.InitialQty AS DECIMAL(18,2)) AS InitialQty,
                        w.TransStatus,
                        w.WipCategory,
                        ISNULL(w.CurrentProcess, '') AS CurrentProcess,
                        ISNULL(w.NextProcess, '') AS NextProcess,
                        LTRIM(RTRIM(w.EffectiveProcess)) AS EffectiveProcess,
                        COALESCE(NULLIF(w.EffectiveProcName, ''), pr.ProcName, w.EffectiveProcess) AS EffectiveProcName,
                        {seqExpr} AS EffectiveProcSeq,
                        COALESCE(NULLIF(w.Area, ''), pr.Area, 'PROD') AS Area,
                        w.CurrentProcessDate,
                        w.StartDate,
                        CASE
                            WHEN w.CurrentProcessDate IS NOT NULL AND w.CurrentProcessDate <= GETDATE()
                                THEN CAST(DATEDIFF(MINUTE, w.CurrentProcessDate, GETDATE()) / 60.0 AS DECIMAL(18,1))
                            ELSE 0
                        END AS AgingHours,
                        ISNULL(w.HoldRemark, '') AS HoldRemark,
                        ISNULL(w.HoldEng, '') AS HoldEng,
                        w.HoldDate,
                        w.LastSyncDate
                    FROM [dbo].[CI_LiveWIP] w
                    LEFT JOIN [dbo].[CI_Product] p ON LTRIM(RTRIM(w.DeviceCode)) = LTRIM(RTRIM(p.DeviceCode))
                    LEFT JOIN [dbo].[CI_Process] pr ON LTRIM(RTRIM(w.EffectiveProcess)) = LTRIM(RTRIM(pr.ProcCode))
                    {dpJoin}
                    WHERE {string.Join(" AND ", whereClauses)}
                    ORDER BY {seqExpr} ASC, w.EffectiveProcess ASC, w.CurrentProcessDate ASC";

                lots = (await connection.QueryAsync<ShopfloorWipLotItem>(sql, p)).ToList();
            }
            catch { }
        }

        if (lots.Count == 0 && !result.LastSyncDate.HasValue)
        {
            result.IsPreviewMode = true;
            if (selectedDeviceRouting.Count > 0)
            {
                lots = GeneratePreviewLotsForDeviceRouting(filter.DeviceCode!.Trim(), selectedDeviceRouting, filter);
            }
            else
            {
                lots = GeneratePreviewWipLots(filter);
                if (result.AvailableDevices.Count == 0)
                {
                    result.AvailableDevices = lots.Select(l => l.DeviceCode).Distinct().OrderBy(x => x).ToList();
                }
            }
        }

        List<ShopfloorProcessStationDto> stations;
        if (selectedDeviceRouting.Count > 0)
        {

            var lotsByProc = lots
                .GroupBy(l => l.EffectiveProcess.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

            stations = new List<ShopfloorProcessStationDto>();
            var includedProcs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var step in selectedDeviceRouting)
            {
                includedProcs.Add(step.ProcCode);
                lotsByProc.TryGetValue(step.ProcCode, out var stepLots);
                stepLots ??= new List<ShopfloorWipLotItem>();

                stations.Add(BuildStationDto(
                    step.ProcCode,
                    step.ProcName,
                    step.Seq,
                    step.Area,
                    filter.Division == "All" ? (stepLots.FirstOrDefault()?.Division ?? "ALL") : filter.Division,
                    stepLots,
                    machineHealthByProc,
                    result.IsPreviewMode));
            }

            foreach (var kvp in lotsByProc)
            {
                if (includedProcs.Contains(kvp.Key)) continue;
                var first = kvp.Value.First();
                stations.Add(BuildStationDto(
                    first.EffectiveProcess,
                    string.IsNullOrWhiteSpace(first.EffectiveProcName) ? first.EffectiveProcess : first.EffectiveProcName,
                    first.EffectiveProcSeq,
                    first.Area,
                    first.Division,
                    kvp.Value,
                    machineHealthByProc,
                    result.IsPreviewMode));
            }

            stations = stations.OrderBy(s => s.ProcSeq).ThenBy(s => s.ProcName).ToList();
        }
        else
        {

            stations = lots
                .GroupBy(l => l.EffectiveProcess.Trim().ToUpperInvariant())
                .Select(g =>
                {
                    var first = g.First();
                    string procCode = first.EffectiveProcess.Trim();
                    string procName = string.IsNullOrWhiteSpace(first.EffectiveProcName) ? procCode : first.EffectiveProcName;

                    int resolvedSeq = canonicalSeqByProc.TryGetValue(procCode, out var dpSeq)
                        ? dpSeq
                        : g.Min(x => x.EffectiveProcSeq);

                    return BuildStationDto(
                        procCode,
                        procName,
                        resolvedSeq,
                        first.Area,
                        string.Join("/", g.Select(x => x.Division).Distinct()),
                        g.ToList(),
                        machineHealthByProc,
                        result.IsPreviewMode);
                })
                .OrderBy(s => s.ProcSeq)
                .ThenBy(s => s.ProcName)
                .ToList();
        }

        result.Stations = stations;
        result.Lots = lots;
        result.TotalWipQty = lots.Sum(x => x.WipQty);
        result.TotalLots = lots.Count;
        result.InProcessQty = lots.Where(x => x.WipCategory == "IN_PROCESS" || x.TransStatus == "TRIN").Sum(x => x.WipQty);
        result.InProcessLots = lots.Count(x => x.WipCategory == "IN_PROCESS" || x.TransStatus == "TRIN");
        result.QueueQty = lots.Where(x => x.WipCategory == "QUEUE" || x.TransStatus == "TROT").Sum(x => x.WipQty);
        result.QueueLots = lots.Count(x => x.WipCategory == "QUEUE" || x.TransStatus == "TROT");
        result.HoldQty = lots.Where(x => x.WipCategory == "HOLD" || x.TransStatus == "HOLD").Sum(x => x.WipQty);
        result.HoldLots = lots.Count(x => x.WipCategory == "HOLD" || x.TransStatus == "HOLD");
        result.ActiveStationsCount = stations.Count;
        result.ActiveDevicesCount = lots.Select(x => x.DeviceCode).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        result.ActivePoCount = lots.Select(x => x.PONumber).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        result.AvgAgingHours = lots.Any() ? Math.Round(lots.Average(x => x.AgingHours), 1) : 0m;
        result.MaxAgingHours = lots.Any() ? Math.Round(lots.Max(x => x.AgingHours), 1) : 0m;

        var evalNow = DateTime.Now;
        var stalePos = lots
            .GroupBy(l => new
            {
                Division = l.Division.Trim().ToUpperInvariant(),
                PONumber = l.PONumber.Trim(),
                DeviceCode = l.DeviceCode.Trim()
            })
            .Select(g =>
            {
                var latestLot = g
                    .OrderByDescending(x => x.CurrentProcessDate ?? x.StartDate ?? DateTime.MinValue)
                    .First();
                DateTime? lastActivity = g.Max(x => x.CurrentProcessDate) ?? g.Max(x => x.StartDate);
                DateTime? minStart = g.Where(x => x.StartDate.HasValue).Select(x => x.StartDate).DefaultIfEmpty(null).Min();

                int staleDays = 0;
                if (lastActivity.HasValue && lastActivity.Value <= evalNow)
                {
                    staleDays = (int)Math.Floor((evalNow - lastActivity.Value).TotalDays);
                }
                else
                {
                    staleDays = (int)Math.Floor((double)g.Max(x => x.AgingHours) / 24.0);
                }

                return new StaleUnclosedPoItem
                {
                    Division = latestLot.Division,
                    PONumber = g.Key.PONumber,
                    DeviceCode = g.Key.DeviceCode,
                    DeviceName = latestLot.DeviceName,
                    LotCount = g.Count(),
                    TotalWipQty = g.Sum(x => x.WipQty),
                    LastStatus = latestLot.TransStatus,
                    LastProcessCode = latestLot.EffectiveProcess,
                    LastProcessName = string.IsNullOrWhiteSpace(latestLot.EffectiveProcName)
                        ? latestLot.EffectiveProcess
                        : latestLot.EffectiveProcName,
                    LastActivityDate = lastActivity,
                    StartDate = minStart,
                    StaleDays = staleDays
                };
            })
            .Where(x => x.StaleDays >= 14)
            .OrderByDescending(x => x.StaleDays)
            .ThenByDescending(x => x.TotalWipQty)
            .ToList();

        result.StaleUnclosedPos = stalePos;
        result.StalePoCount30Days = stalePos.Count(x => x.StaleDays >= result.StalePoDefaultThresholdDays);
        result.StalePosPayloadJson = JsonSerializer.Serialize(stalePos.Select(p => new
        {
            division = p.Division,
            poNumber = p.PONumber,
            deviceCode = p.DeviceCode,
            deviceName = p.DeviceName,
            lotCount = p.LotCount,
            totalWipQty = p.TotalWipQty,
            lastStatus = p.LastStatus,
            lastProcessCode = p.LastProcessCode,
            lastProcessName = p.LastProcessName,
            lastActivityDate = p.LastActivityDate?.ToString("dd MMM yyyy HH:mm") ?? "-",
            startDate = p.StartDate?.ToString("dd MMM yyyy") ?? "-",
            staleDays = p.StaleDays
        }));

        // Load historical & latest WIP > WIP MAX breach alerts from CI_WipAlertHistory
        try
        {
            bool hasAlertHistory = await connection.ExecuteScalarAsync<int>(
                "SELECT COUNT(1) FROM sys.tables WHERE name = 'CI_WipAlertHistory' AND schema_id = SCHEMA_ID('dbo')") > 0;

            if (hasAlertHistory)
            {
                var ap = new DynamicParameters();
                var aWhere = new List<string> { "ActualWipQty > WipMax" };
                if (!string.IsNullOrWhiteSpace(filter.Division) && !string.Equals(filter.Division, "All", StringComparison.OrdinalIgnoreCase))
                {
                    aWhere.Add("UPPER(LTRIM(RTRIM(Division))) = UPPER(@Division)");
                    ap.Add("@Division", filter.Division.Trim());
                }
                if (!string.IsNullOrWhiteSpace(filter.DeviceCode))
                {
                    aWhere.Add("LTRIM(RTRIM(DeviceCode)) = @DeviceCode");
                    ap.Add("@DeviceCode", filter.DeviceCode.Trim());
                }

                string alertSql = $@"
                    SELECT TOP 1500
                        AlertDate, AlertHour, Division, DeviceCode, ProcCode,
                        COALESCE(NULLIF(ProcName, ''), ProcCode) AS ProcName,
                        COALESCE(NULLIF(Area, ''), 'PROD') AS Area,
                        WeekCode, DemandPerWeek, DemandPerDay, WipMin, WipMax,
                        ActualWipQty, QueueWipQty, InProcessWipQty, HoldWipQty,
                        ExcessWipQty, ExcessPercent, LotCount, AlertSeverity, RecordedAt
                    FROM [dbo].[CI_WipAlertHistory]
                    WHERE {string.Join(" AND ", aWhere)}
                    ORDER BY AlertDate DESC, AlertHour DESC, ExcessWipQty DESC";

                var alerts = (await connection.QueryAsync<WipOverMaxAlertItem>(alertSql, ap)).ToList();
                if (alerts.Count > 0)
                {
                    var latestDate = alerts[0].AlertDate;
                    var latestHour = alerts[0].AlertHour;
                    foreach (var a in alerts)
                    {
                        a.IsLatestSnapshot = (a.AlertDate == latestDate && a.AlertHour == latestHour);
                    }
                    result.WipOverMaxAlerts = alerts;
                    result.ActiveWipOverMaxCount = alerts.Count(a => a.IsLatestSnapshot);
                    result.WipOverMaxPayloadJson = JsonSerializer.Serialize(alerts.Select(a => new
                    {
                        alertDate = a.AlertDate.ToString("dd MMM yyyy"),
                        alertDateIso = a.AlertDate.ToString("yyyy-MM-dd"),
                        alertHour = a.AlertHour,
                        timeLabel = $"{a.AlertDate:dd MMM yyyy} {a.AlertHour:D2}:00",
                        division = a.Division,
                        deviceCode = a.DeviceCode,
                        procCode = a.ProcCode,
                        procName = a.ProcName,
                        area = a.Area,
                        weekCode = a.WeekCode,
                        demandPerWeek = a.DemandPerWeek,
                        demandPerDay = a.DemandPerDay,
                        wipMin = a.WipMin,
                        wipMax = a.WipMax,
                        actualWipQty = a.ActualWipQty,
                        queueWipQty = a.QueueWipQty,
                        inProcessWipQty = a.InProcessWipQty,
                        holdWipQty = a.HoldWipQty,
                        excessWipQty = a.ExcessWipQty,
                        excessPercent = a.ExcessPercent,
                        lotCount = a.LotCount,
                        severity = a.AlertSeverity,
                        recordedAt = a.RecordedAt.ToString("dd MMM yyyy HH:mm"),
                        isLatest = a.IsLatestSnapshot
                    }));
                }
            }
        }
        catch { }

        // Only serialize heavy 3D/2D map payload when a specific DeviceCode is selected
        bool renderMap = !string.IsNullOrWhiteSpace(filter.DeviceCode);
        if (renderMap)
        {
            var mapPayload = new
            {
                isPreviewMode = result.IsPreviewMode,
                stations = stations.Select(s => new
                {
                    procCode = s.ProcCode,
                    procName = s.ProcName,
                    procSeq = s.ProcSeq,
                    area = s.Area,
                    division = s.Division,
                    machineCount = s.MachineCount,
                    inprMachines = s.RunningMachinesCount,
                    idleMachines = s.IdleMachinesCount,
                    byofMachines = s.BuyoffMachinesCount,
                    downMachines = s.DownMachinesCount,
                    iconType = s.MachineTypeIcon,
                    queueQty = s.QueueWipQty,
                    queueLots = s.QueueLotCount,
                    inProcessQty = s.InProcessWipQty,
                    inProcessLots = s.InProcessLotCount,
                    holdQty = s.HoldWipQty,
                    holdLots = s.HoldLotCount,
                    totalQty = s.TotalStationWipQty,
                    totalLots = s.TotalStationLots,
                    avgAgingHours = s.AvgAgingHours,
                    maxAgingHours = s.MaxAgingHours,
                    topDevices = s.TopDevices,
                    lots = s.Lots.Take(100).Select(l => new
                    {
                        division = l.Division,
                        deviceCode = l.DeviceCode,
                        deviceName = l.DeviceName,
                        poNumber = l.PONumber,
                        serialPaperNo = l.SerialPaperNo,
                        wipQty = l.WipQty,
                        transStatus = l.TransStatus,
                        wipCategory = l.WipCategory,
                        currentProcess = l.CurrentProcess,
                        nextProcess = l.NextProcess,
                        agingHours = l.AgingHours,
                        currentProcessDate = l.CurrentProcessDate?.ToString("dd MMM yyyy HH:mm") ?? "-",
                        holdRemark = l.HoldRemark,
                        holdEng = l.HoldEng
                    })
                })
            };
            result.MapPayloadJson = JsonSerializer.Serialize(mapPayload);
        }
        else
        {
            result.MapPayloadJson = "{\"isPreviewMode\":false,\"stations\":[]}";
        }

        return result;
    }

    private static ShopfloorProcessStationDto BuildStationDto(
        string procCode,
        string procName,
        int procSeq,
        string area,
        string division,
        List<ShopfloorWipLotItem> stepLots,
        Dictionary<string, ProcMachineHealth> machineHealthByProc,
        bool isPreviewMode)
    {
        var queueLots = stepLots.Where(x => x.WipCategory == "QUEUE" || x.TransStatus == "TROT").ToList();
        var inProcLots = stepLots.Where(x => x.WipCategory == "IN_PROCESS" || x.TransStatus == "TRIN").ToList();
        var holdLots = stepLots.Where(x => x.WipCategory == "HOLD" || x.TransStatus == "HOLD").ToList();

        machineHealthByProc.TryGetValue(procCode, out var mh);
        int machCnt = mh != null && mh.Total > 0
            ? mh.Total
            : (isPreviewMode ? EstimatePreviewMachineCount(procName) : 1);

        return new ShopfloorProcessStationDto
        {
            ProcCode = procCode,
            ProcName = procName,
            ProcSeq = procSeq,
            Area = string.IsNullOrWhiteSpace(area) ? "PROD" : area,
            Division = division,
            MachineCount = machCnt,
            RunningMachinesCount = mh?.Inpr ?? 0,
            IdleMachinesCount = mh?.Idle ?? 0,
            BuyoffMachinesCount = mh?.Byof ?? 0,
            DownMachinesCount = mh?.Down ?? 0,
            MachineTypeIcon = ResolveMachineIconType(procName),
            QueueWipQty = queueLots.Sum(x => x.WipQty),
            QueueLotCount = queueLots.Count,
            InProcessWipQty = inProcLots.Sum(x => x.WipQty),
            InProcessLotCount = inProcLots.Count,
            HoldWipQty = holdLots.Sum(x => x.WipQty),
            HoldLotCount = holdLots.Count,
            AvgAgingHours = stepLots.Any() ? Math.Round(stepLots.Average(x => x.AgingHours), 1) : 0m,
            MaxAgingHours = stepLots.Any() ? Math.Round(stepLots.Max(x => x.AgingHours), 1) : 0m,
            TopDevices = stepLots.GroupBy(x => x.DeviceCode)
                                 .OrderByDescending(dg => dg.Sum(x => x.WipQty))
                                 .Take(3)
                                 .Select(dg => dg.Key)
                                 .ToList(),
            Lots = stepLots.OrderByDescending(x => x.TransStatus == "HOLD")
                           .ThenByDescending(x => x.AgingHours)
                           .ToList()
        };
    }

    private static List<ShopfloorWipLotItem> GeneratePreviewLotsForDeviceRouting(
        string deviceCode,
        List<DeviceRoutingStepRow> routing,
        ShopfloorWipFilter filter)
    {
        var rnd = new Random(deviceCode.GetHashCode(StringComparison.OrdinalIgnoreCase));
        var now = DateTime.Now;
        var list = new List<ShopfloorWipLotItem>();
        int poSeed = 460100;
        string div = string.Equals(filter.Division, "All", StringComparison.OrdinalIgnoreCase) ? "AIS" : filter.Division;

        for (int i = 0; i < routing.Count; i++)
        {
            var st = routing[i];
            int lotCnt = rnd.Next(0, 4);
            for (int j = 0; j < lotCnt; j++)
            {
                double roll = rnd.NextDouble();
                string status = roll < 0.50 ? "TROT" : (roll < 0.90 ? "TRIN" : "HOLD");
                if (!string.IsNullOrWhiteSpace(filter.StatusFilter) &&
                    !string.Equals(filter.StatusFilter, "All", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(status, filter.StatusFilter, StringComparison.OrdinalIgnoreCase))
                    continue;

                string cat = status == "TRIN" ? "IN_PROCESS" : (status == "TROT" ? "QUEUE" : "HOLD");
                decimal qty = rnd.Next(8, 60) * 100m;
                decimal ageHrs = status == "HOLD" ? rnd.Next(12, 48) : (status == "TROT" ? rnd.Next(2, 24) : rnd.Next(1, 8));
                string prevCode = i > 0 ? routing[i - 1].ProcCode : st.ProcCode;
                string nextCode = i < routing.Count - 1 ? routing[i + 1].ProcCode : "";

                list.Add(new ShopfloorWipLotItem
                {
                    Division = div,
                    DeviceCode = deviceCode,
                    DeviceName = $"Device {deviceCode}",
                    PONumber = $"PO{poSeed++}",
                    SerialPaperNo = $"SP-{st.ProcCode}-{100 + j}",
                    WipQty = qty,
                    InitialQty = qty,
                    TransStatus = status,
                    WipCategory = cat,
                    CurrentProcess = status == "TROT" ? prevCode : st.ProcCode,
                    NextProcess = status == "TROT" ? st.ProcCode : nextCode,
                    EffectiveProcess = st.ProcCode,
                    EffectiveProcName = st.ProcName,
                    EffectiveProcSeq = st.Seq,
                    Area = st.Area,
                    CurrentProcessDate = now.AddHours(-(double)ageHrs),
                    StartDate = now.Date.AddDays(-2),
                    AgingHours = ageHrs,
                    HoldRemark = status == "HOLD" ? "Process parameter verification" : "",
                    HoldEng = status == "HOLD" ? "PE-Eng-04" : "",
                    HoldDate = status == "HOLD" ? now.AddHours(-(double)ageHrs) : null
                });
            }
        }

        return list;
    }

    private static string ResolveMachineIconType(string procName)
    {
        string d = (procName ?? "").ToUpperInvariant();
        if (d.Contains("SAW") || d.Contains("CUT") || d.Contains("WAFER") || d.Contains("GRIND")) return "sawing";
        if (d.Contains("DIE ATTACH") || d.Contains("CHIP ATTACH") || d.Contains("MOUNT")) return "dieattach";
        if (d.Contains("WIRE BOND") || d.Contains("BOND")) return "wirebond";
        if (d.Contains("SMT") || d.Contains("REFLOW") || d.Contains("DISPENS") || d.Contains("SPUTTER")) return "smt";
        if (d.Contains("OVEN") || d.Contains("CURE") || d.Contains("BAKE") || d.Contains("FURNACE") || d.Contains("SINTER") || d.Contains("DRY")) return "oven";
        if (d.Contains("WELD") || d.Contains("SEAL") || d.Contains("CAP")) return "weld";
        if (d.Contains("TEST") || d.Contains("LEAK") || d.Contains("SIGNAL") || d.Contains("NOISE") || d.Contains("BURN")) return "test";
        if (d.Contains("INSPECT") || d.Contains("VISUAL") || d.Contains("AQL") || d.Contains("QA")) return "inspect";
        if (d.Contains("PACK") || d.Contains("LABEL") || d.Contains("MARK") || d.Contains("LASER")) return "pack";
        return "generic";
    }

    private static int EstimatePreviewMachineCount(string procName)
    {
        string d = (procName ?? "").ToUpperInvariant();
        if (d.Contains("WIRE BOND")) return 18;
        if (d.Contains("DIE ATTACH")) return 14;
        if (d.Contains("WELD") || d.Contains("SEAL")) return 12;
        if (d.Contains("TEST")) return 22;
        if (d.Contains("INSPECT")) return 8;
        if (d.Contains("OVEN") || d.Contains("CURE")) return 6;
        return 5;
    }

    private static List<ShopfloorWipLotItem> GeneratePreviewWipLots(ShopfloorWipFilter filter)
    {
        var sampleStations = new (int Seq, string Code, string Name, string Area, string Div)[]
        {
            (10, "P_SAW",  "Wafer Sawing & Dicing",       "Front-End", "AIS"),
            (20, "P_DA",   "Die / Chip Attach",           "Front-End", "AIS"),
            (30, "P_CURE", "Epoxy Oven Curing",           "Front-End", "AIS"),
            (40, "P_WB",   "Wire Bonding",                "Assembly",  "AIS"),
            (50, "P_VIS1", "Post-Bond Visual Inspection", "Assembly",  "AIS"),
            (60, "P_CAP",  "Cap Assembly & Pre-Welding",  "Sealing",   "AIS"),
            (70, "P_WELD", "Hermetic Welding & Sealing",  "Sealing",   "AIS"),
            (80, "P_LEAK", "Fine / Gross Leak Test",      "Testing",   "MLS"),
            (90, "P_TEST", "Final Electrical & Signal Test","Testing", "MLS"),
            (100,"P_MARK", "Laser Marking",               "Back-End",  "OPTIC"),
            (110,"P_QA",   "OQA Sampling Inspection",     "Back-End",  "OPTIC"),
            (120,"P_PACK", "Tape & Reel Packing",         "Back-End",  "MLS")
        };

        var devices = new[] { "96357699", "56306273S", "56306337", "96326073", "26305643S" };
        var rnd = new Random(2026);
        var now = DateTime.Now;
        var list = new List<ShopfloorWipLotItem>();
        int poSeed = 450100;

        for (int i = 0; i < sampleStations.Length; i++)
        {
            var st = sampleStations[i];
            if (!string.Equals(filter.Division, "All", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(st.Div, filter.Division, StringComparison.OrdinalIgnoreCase))
                continue;

            int lotCnt = rnd.Next(3, 8);
            for (int j = 0; j < lotCnt; j++)
            {
                string dev = devices[rnd.Next(devices.Length)];
                string po = $"PO{poSeed++}";
                string sp = $"SP-{st.Code}-{100 + j}";
                double roll = rnd.NextDouble();
                string status = roll < 0.48 ? "TROT" : (roll < 0.88 ? "TRIN" : "HOLD");
                string cat = status == "TRIN" ? "IN_PROCESS" : (status == "TROT" ? "QUEUE" : "HOLD");
                decimal qty = rnd.Next(12, 95) * 100m;
                decimal ageHrs = status == "HOLD" ? rnd.Next(14, 52) : (status == "TROT" ? rnd.Next(3, 28) : rnd.Next(1, 9));

                string prevCode = i > 0 ? sampleStations[i - 1].Code : st.Code;
                string nextCode = i < sampleStations.Length - 1 ? sampleStations[i + 1].Code : "";

                var item = new ShopfloorWipLotItem
                {
                    Division = st.Div,
                    DeviceCode = dev,
                    DeviceName = $"Device {dev}",
                    PONumber = po,
                    SerialPaperNo = sp,
                    WipQty = qty,
                    InitialQty = qty + rnd.Next(0, 5) * 10m,
                    TransStatus = status,
                    WipCategory = cat,
                    CurrentProcess = status == "TROT" ? prevCode : st.Code,
                    NextProcess = status == "TROT" ? st.Code : nextCode,
                    EffectiveProcess = st.Code,
                    EffectiveProcName = st.Name,
                    EffectiveProcSeq = st.Seq,
                    Area = st.Area,
                    CurrentProcessDate = now.AddHours(-(double)ageHrs),
                    StartDate = now.Date.AddDays(-2),
                    AgingHours = ageHrs,
                    HoldRemark = status == "HOLD" ? "Yield threshold check / parameter verification" : "",
                    HoldEng = status == "HOLD" ? "PE-Eng-04" : "",
                    HoldDate = status == "HOLD" ? now.AddHours(-(double)ageHrs) : null
                };

                if (!string.IsNullOrWhiteSpace(filter.StatusFilter) &&
                    !string.Equals(filter.StatusFilter, "All", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(item.TransStatus, filter.StatusFilter, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!string.IsNullOrWhiteSpace(filter.DeviceCode) &&
                    !string.Equals(item.DeviceCode, filter.DeviceCode, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!string.IsNullOrWhiteSpace(filter.SearchTerm) &&
                    !item.PONumber.Contains(filter.SearchTerm, StringComparison.OrdinalIgnoreCase) &&
                    !item.SerialPaperNo.Contains(filter.SearchTerm, StringComparison.OrdinalIgnoreCase) &&
                    !item.DeviceCode.Contains(filter.SearchTerm, StringComparison.OrdinalIgnoreCase) &&
                    !item.EffectiveProcName.Contains(filter.SearchTerm, StringComparison.OrdinalIgnoreCase))
                    continue;

                list.Add(item);
            }
        }

        var staleSamples = new (string Div, string Po, string Sp, string Dev, int StationIdx, string Status, decimal Qty, int DaysOld)[]
        {
            ("AIS", "511000241109", "511000241109-2", "96357699", 3, "TROT", 800m, 42),
            ("MLS", "521000118402", "521000118402-1", "56306273S", 7, "TROT", 500m, 68),
            ("OPTIC", "531000094215", "531000094215-4", "96326073", 9, "HOLD", 492m, 115)
        };
        foreach (var s in staleSamples)
        {
            if (!string.Equals(filter.Division, "All", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(s.Div, filter.Division, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!string.IsNullOrWhiteSpace(filter.StatusFilter) &&
                !string.Equals(filter.StatusFilter, "All", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(s.Status, filter.StatusFilter, StringComparison.OrdinalIgnoreCase))
                continue;

            var st = sampleStations[s.StationIdx];
            var prev = sampleStations[Math.Max(0, s.StationIdx - 1)];
            var oldDate = now.AddDays(-s.DaysOld);
            list.Add(new ShopfloorWipLotItem
            {
                Division = s.Div,
                DeviceCode = s.Dev,
                DeviceName = $"Device {s.Dev}",
                PONumber = s.Po,
                SerialPaperNo = s.Sp,
                WipQty = s.Qty,
                InitialQty = s.Qty,
                TransStatus = s.Status,
                WipCategory = s.Status == "TROT" ? "QUEUE" : "HOLD",
                CurrentProcess = s.Status == "TROT" ? prev.Code : st.Code,
                NextProcess = s.Status == "TROT" ? st.Code : "",
                EffectiveProcess = st.Code,
                EffectiveProcName = st.Name,
                EffectiveProcSeq = st.Seq,
                Area = st.Area,
                CurrentProcessDate = oldDate,
                StartDate = oldDate.Date.AddDays(-3),
                AgingHours = s.DaysOld * 24m,
                HoldRemark = s.Status == "HOLD" ? "Pending QA disposition (stale PO)" : "",
                HoldEng = s.Status == "HOLD" ? "QA-Eng-02" : "",
                HoldDate = s.Status == "HOLD" ? oldDate : null
            });
        }

        return list;
    }
}
