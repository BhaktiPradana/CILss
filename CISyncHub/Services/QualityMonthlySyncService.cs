using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using CISyncHub.Models;

namespace CISyncHub.Services;

// Monthly Yield, Rework & Reclaim snapshot per Division/Device -> CI_QualityMonthly
public class QualityMonthlySyncService
{
    public static readonly DateTime MonitoringStart = new(2026, 1, 1);

    private readonly string _destConnStr;
    private readonly Action<string> _logger;

    public QualityMonthlySyncService(string destConnStr, Action<string> logger)
    {
        _destConnStr = destConnStr;
        _logger = logger;
    }

    public async Task EnsureDestinationTableExistsAsync(CancellationToken ct = default)
    {
        const string ddl = @"
IF OBJECT_ID('dbo.CI_QualityMonthly', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.CI_QualityMonthly (
        PeriodYear          SMALLINT        NOT NULL,
        PeriodMonth         TINYINT         NOT NULL,
        Division            NVARCHAR(20)    NOT NULL,
        DeviceCode          NVARCHAR(100)   NOT NULL,
        DeviceName          NVARCHAR(255)   NULL,
        DeviceGroupCode     NVARCHAR(100)   NULL,
        DeviceGroupName     NVARCHAR(255)   NULL,
        DeviceFamily        NVARCHAR(255)   NULL,
        TotalLots           INT             NOT NULL DEFAULT (0),
        QtyIn               DECIMAL(18,2)   NOT NULL DEFAULT (0),
        QtyFeOut            DECIMAL(18,2)   NULL,
        QtyOutFpy           DECIMAL(18,2)   NOT NULL DEFAULT (0),
        QtyDefect           DECIMAL(18,2)   NOT NULL DEFAULT (0),
        QtyReworkIn         DECIMAL(18,2)   NOT NULL DEFAULT (0),
        QtyReworkOut        DECIMAL(18,2)   NOT NULL DEFAULT (0),
        QtyRetest           DECIMAL(18,2)   NOT NULL DEFAULT (0),
        QtyReclaimIn        DECIMAL(18,2)   NOT NULL DEFAULT (0),
        QtyReclaimOut       DECIMAL(18,2)   NOT NULL DEFAULT (0),
        QtyOutFinal         DECIMAL(18,2)   NOT NULL DEFAULT (0),
        FpyPercent          DECIMAL(9,2)    NULL,
        OverallYieldPercent DECIMAL(9,2)    NULL,
        ReworkHours         DECIMAL(18,4)   NULL,
        ReclaimHours        DECIMAL(18,4)   NULL,
        SourceServer        NVARCHAR(100)   NULL,
        SourceDatabase      NVARCHAR(100)   NULL,
        LastSyncDate        DATETIME        NOT NULL DEFAULT (GETDATE()),
        CONSTRAINT PK_CI_QualityMonthly PRIMARY KEY CLUSTERED (Division, PeriodYear, PeriodMonth, DeviceCode)
    );
    CREATE NONCLUSTERED INDEX IX_CI_QualityMonthly_Period
        ON dbo.CI_QualityMonthly (PeriodYear, PeriodMonth)
        INCLUDE (Division, DeviceGroupName, QtyIn, QtyOutFpy, QtyOutFinal, ReworkHours, ReclaimHours);
    CREATE NONCLUSTERED INDEX IX_CI_QualityMonthly_Device ON dbo.CI_QualityMonthly (DeviceCode);
END;";
        using var conn = new SqlConnection(_destConnStr);
        await conn.OpenAsync(ct);
        using var cmd = new SqlCommand(ddl, conn);
        await cmd.ExecuteNonQueryAsync(ct);
        _logger("✅ Table [dbo].[CI_QualityMonthly] is ready.");
    }

    // fromMonth = null -> auto: full backfill from Jan 2026 when empty, else previous + current month
    public async Task<SyncResult> SyncSourceAsync(SyncSourceConfig source, DateTime? fromMonth = null, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var result = new SyncResult { TaskName = "Quality Monthly Sync", Division = source.Division };
        try
        {
            string? sql = GetSourceQuery(source.Division);
            if (sql == null)
            {
                _logger($"ℹ️ Quality sync not defined for division {source.Division}.");
                result.Success = true;
                return result;
            }

            DateTime start = fromMonth ?? await ResolveAutoStartAsync(source.Division, ct);
            if (start < MonitoringStart) start = MonitoringStart;
            start = new DateTime(start.Year, start.Month, 1);
            DateTime lastMonth = new(DateTime.Today.Year, DateTime.Today.Month, 1);

            _logger($"[QUALITY] {source.Division}: {start:yyyy-MM} → {lastMonth:yyyy-MM}");
            for (var month = start; month <= lastMonth; month = month.AddMonths(1))
            {
                ct.ThrowIfCancellationRequested();
                var dt = await ExtractMonthAsync(source, sql, month, ct);
                result.RecordsExtracted += dt.Rows.Count;
                result.RecordsUpserted += await ReplaceMonthAsync(source.Division, month, dt, ct);
                _logger($"   {source.Division} {month:yyyy-MM}: {dt.Rows.Count:N0} devices");
            }

            result.Success = true;
            _logger($"✅ [QUALITY] {source.Division}: {result.RecordsUpserted:N0} rows saved.");
        }
        catch (Exception ex)
        {
            result.Success = false;
            result.ErrorMessage = ex.Message;
            _logger($"❌ [QUALITY] {source.Division}: {ex.Message}");
        }
        finally
        {
            sw.Stop();
            result.Duration = sw.Elapsed;
        }
        return result;
    }

    private async Task<DateTime> ResolveAutoStartAsync(string division, CancellationToken ct)
    {
        using var conn = new SqlConnection(_destConnStr);
        await conn.OpenAsync(ct);
        using var cmd = new SqlCommand("SELECT COUNT(1) FROM dbo.CI_QualityMonthly WHERE Division = @Div", conn);
        cmd.Parameters.AddWithValue("@Div", division);
        int existing = Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
        return existing == 0 ? MonitoringStart : new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(-1);
    }

    private static DataTable CreateTable()
    {
        var dt = new DataTable();
        dt.Columns.Add("PeriodYear", typeof(short));
        dt.Columns.Add("PeriodMonth", typeof(byte));
        dt.Columns.Add("Division", typeof(string));
        dt.Columns.Add("DeviceCode", typeof(string));
        dt.Columns.Add("DeviceName", typeof(string));
        dt.Columns.Add("DeviceGroupCode", typeof(string));
        dt.Columns.Add("DeviceGroupName", typeof(string));
        dt.Columns.Add("DeviceFamily", typeof(string));
        dt.Columns.Add("TotalLots", typeof(int));
        dt.Columns.Add("QtyIn", typeof(decimal));
        dt.Columns.Add("QtyFeOut", typeof(decimal));
        dt.Columns.Add("QtyOutFpy", typeof(decimal));
        dt.Columns.Add("QtyDefect", typeof(decimal));
        dt.Columns.Add("QtyReworkIn", typeof(decimal));
        dt.Columns.Add("QtyReworkOut", typeof(decimal));
        dt.Columns.Add("QtyRetest", typeof(decimal));
        dt.Columns.Add("QtyReclaimIn", typeof(decimal));
        dt.Columns.Add("QtyReclaimOut", typeof(decimal));
        dt.Columns.Add("QtyOutFinal", typeof(decimal));
        dt.Columns.Add("FpyPercent", typeof(decimal));
        dt.Columns.Add("OverallYieldPercent", typeof(decimal));
        dt.Columns.Add("ReworkHours", typeof(decimal));
        dt.Columns.Add("ReclaimHours", typeof(decimal));
        dt.Columns.Add("SourceServer", typeof(string));
        dt.Columns.Add("SourceDatabase", typeof(string));
        return dt;
    }

    private async Task<DataTable> ExtractMonthAsync(SyncSourceConfig source, string sql, DateTime month, CancellationToken ct)
    {
        var dt = CreateTable();
        using var conn = new SqlConnection(source.ConnectionString);
        await conn.OpenAsync(ct);
        using var cmd = new SqlCommand(sql, conn) { CommandTimeout = 600 };
        cmd.Parameters.Add(new SqlParameter("@StartDate", SqlDbType.Date) { Value = month });
        cmd.Parameters.Add(new SqlParameter("@EndDate", SqlDbType.Date) { Value = month.AddMonths(1).AddDays(-1) });

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            string code = (Str(r, "DeviceCode") ?? "").Trim();
            if (string.IsNullOrWhiteSpace(code) || !seen.Add(code)) continue;

            decimal qtyIn = Dec(r, "QtyIn");
            decimal outFpy = Dec(r, "QtyOutFpy");
            decimal outFinal = Dec(r, "QtyOutFinal");

            dt.Rows.Add(
                (short)month.Year, (byte)month.Month, source.Division, code.Trim(),
                Str(r, "DeviceName"), Str(r, "DeviceGroupCode"), Str(r, "DeviceGroupName"), Str(r, "DeviceFamily"),
                Convert.ToInt32(Dec(r, "TotalLots")),
                qtyIn, DecOrNull(r, "QtyFeOut"), outFpy, Dec(r, "QtyDefect"),
                Dec(r, "QtyReworkIn"), Dec(r, "QtyReworkOut"), Dec(r, "QtyRetest"),
                Dec(r, "QtyReclaimIn"), Dec(r, "QtyReclaimOut"), outFinal,
                Pct(outFpy, qtyIn), Pct(outFinal, qtyIn),
                DecOrNull(r, "ReworkHours"), DecOrNull(r, "ReclaimHours"),
                source.ServerName, source.DatabaseName);
        }
        return dt;
    }

    private async Task<int> ReplaceMonthAsync(string division, DateTime month, DataTable dt, CancellationToken ct)
    {
        using var conn = new SqlConnection(_destConnStr);
        await conn.OpenAsync(ct);
        using var tx = conn.BeginTransaction();

        using (var del = new SqlCommand("DELETE FROM dbo.CI_QualityMonthly WHERE Division = @Div AND PeriodYear = @Y AND PeriodMonth = @M", conn, tx))
        {
            del.Parameters.AddWithValue("@Div", division);
            del.Parameters.AddWithValue("@Y", month.Year);
            del.Parameters.AddWithValue("@M", month.Month);
            await del.ExecuteNonQueryAsync(ct);
        }

        if (dt.Rows.Count > 0)
        {
            using var bulk = new SqlBulkCopy(conn, SqlBulkCopyOptions.Default, tx)
            {
                DestinationTableName = "dbo.CI_QualityMonthly",
                BulkCopyTimeout = 300
            };
            foreach (DataColumn c in dt.Columns) bulk.ColumnMappings.Add(c.ColumnName, c.ColumnName);
            await bulk.WriteToServerAsync(dt, ct);
        }

        tx.Commit();
        return dt.Rows.Count;
    }

    private static string? Str(IDataRecord r, string col)
    {
        int i = r.GetOrdinal(col);
        return r.IsDBNull(i) ? null : Convert.ToString(r.GetValue(i))?.Trim();
    }

    private static decimal Dec(IDataRecord r, string col) => DecOrNull(r, col) ?? 0m;

    private static decimal? DecOrNull(IDataRecord r, string col)
    {
        int i = r.GetOrdinal(col);
        return r.IsDBNull(i) ? null : Convert.ToDecimal(r.GetValue(i));
    }

    private static object Pct(decimal num, decimal den) =>
        den <= 0 ? DBNull.Value : Math.Round(num * 100m / den, 2);

    private static string? GetSourceQuery(string division) => division.ToUpperInvariant() switch
    {
        "AIS" => AisSql,
        "MLS" => MlsSql,
        "OPTIC" => OpticSql,
        _ => null
    };

    // AIS: FPY by dmDefectMaster.IsIncludedToYield, final = FPY out + rework + retest + reclaim
    private const string AisSql = @"
;WITH SelectedLots AS (
    SELECT d.DeviceCode, d.SerialPaperNo, CAST(COALESCE(d.Qty, 0) AS DECIMAL(18,2)) AS QtyLoading
    FROM dbo.dmPChartDetail d WITH (NOLOCK)
    INNER JOIN dbo.dmPChartHeader h WITH (NOLOCK) ON d.PONumber = h.PONumber
    WHERE d.FinishDate >= @StartDate AND d.FinishDate < DATEADD(DAY, 1, @EndDate)
      AND d.TransStatus = 'FNSH' AND h.POType <> 'REWORK'
),
MonthlyLoading AS (
    SELECT DeviceCode, COUNT(DISTINCT SerialPaperNo) AS TotalLots, SUM(QtyLoading) AS QtyLoading
    FROM SelectedLots GROUP BY DeviceCode
),
DefectMasterFlag AS (
    SELECT DefectCode, MAX(CASE WHEN IsIncludedToYield = 'YES' THEN 1 ELSE 0 END) AS IncludeYield
    FROM dbo.dmDefectMaster WITH (NOLOCK) GROUP BY DefectCode
),
DefectByDevice AS (
    SELECT p.DeviceCode,
        SUM(CASE WHEN m.IncludeYield = 1 THEN CAST(COALESCE(df.QuantityDefectFirst, 0) AS DECIMAL(18,2)) ELSE 0 END) AS QtyDefectFPY,
        SUM(CASE WHEN df.IsRetest = 'YES'
                 THEN CAST(COALESCE(df.QuantityDefectFirst, 0) AS DECIMAL(18,2)) - CAST(COALESCE(df.QuantityDefect, 0) AS DECIMAL(18,2))
                 ELSE 0 END) AS QtyRetest
    FROM dbo.dmPChart p WITH (NOLOCK)
    INNER JOIN dbo.dmPChartDefect df WITH (NOLOCK) ON p.ID = df.ID
    INNER JOIN (SELECT DISTINCT DeviceCode, SerialPaperNo FROM SelectedLots) l
        ON p.DeviceCode = l.DeviceCode AND p.SerialPaperNo = l.SerialPaperNo
    LEFT JOIN DefectMasterFlag m ON df.DefectCode = m.DefectCode
    GROUP BY p.DeviceCode
),
MonthlyRework AS (
    SELECT d.DeviceCode,
        SUM(CAST(COALESCE(d.Qty, 0) AS DECIMAL(18,2))) AS QtyReworkIn,
        SUM(CAST(COALESCE(d.QtyOut, 0) AS DECIMAL(18,2))) AS QtyReworkOut
    FROM dbo.dmPChartDetail d WITH (NOLOCK)
    INNER JOIN dbo.dmPChartHeader h WITH (NOLOCK) ON d.PONumber = h.PONumber
    WHERE d.FinishDate >= @StartDate AND d.FinishDate < DATEADD(DAY, 1, @EndDate)
      AND d.TransStatus = 'FNSH' AND h.POType = 'REWORK'
    GROUP BY d.DeviceCode
),
MonthlyReclaim AS (
    SELECT DeviceCode,
        SUM(CAST(COALESCE(QtyIn, 0) AS DECIMAL(18,2))) AS QtyReclaimIn,
        SUM(CAST(COALESCE(QtyOut, 0) AS DECIMAL(18,2))) AS QtyReclaimOut
    FROM dbo.dmPOReclaimHeader WITH (NOLOCK)
    WHERE POStatus = 'CLOSE' AND FinishYield = 'YES'
      AND FinishYieldDate >= @StartDate AND FinishYieldDate < DATEADD(DAY, 1, @EndDate)
    GROUP BY DeviceCode
),
Devices AS (
    SELECT DeviceCode FROM MonthlyLoading
    UNION SELECT DeviceCode FROM MonthlyRework
    UNION SELECT DeviceCode FROM MonthlyReclaim
)
SELECT
    x.DeviceCode, dv.DeviceName, g.DeviceGroupCode, g.DeviceGroupName,
    CAST(dv.DeviceProductCode AS NVARCHAR(255)) AS DeviceFamily,
    COALESCE(l.TotalLots, 0) AS TotalLots,
    COALESCE(l.QtyLoading, 0) AS QtyIn,
    CAST(NULL AS DECIMAL(18,2)) AS QtyFeOut,
    COALESCE(l.QtyLoading, 0) - COALESCE(d.QtyDefectFPY, 0) AS QtyOutFpy,
    COALESCE(d.QtyDefectFPY, 0) AS QtyDefect,
    COALESCE(w.QtyReworkIn, 0) AS QtyReworkIn,
    COALESCE(w.QtyReworkOut, 0) AS QtyReworkOut,
    COALESCE(d.QtyRetest, 0) AS QtyRetest,
    COALESCE(r.QtyReclaimIn, 0) AS QtyReclaimIn,
    COALESCE(r.QtyReclaimOut, 0) AS QtyReclaimOut,
    COALESCE(l.QtyLoading, 0) - COALESCE(d.QtyDefectFPY, 0) + COALESCE(w.QtyReworkOut, 0)
        + COALESCE(d.QtyRetest, 0) + COALESCE(r.QtyReclaimOut, 0) AS QtyOutFinal,
    CAST(NULL AS DECIMAL(18,4)) AS ReworkHours,
    CAST(COALESCE(r.QtyReclaimIn, 0) * CAST(COALESCE(p.ReclaimParameterHours, 0) AS DECIMAL(18,6)) / 1000.0 AS DECIMAL(18,4)) AS ReclaimHours
FROM Devices x
LEFT JOIN MonthlyLoading l ON x.DeviceCode = l.DeviceCode
LEFT JOIN DefectByDevice d ON x.DeviceCode = d.DeviceCode
LEFT JOIN MonthlyRework w ON x.DeviceCode = w.DeviceCode
LEFT JOIN MonthlyReclaim r ON x.DeviceCode = r.DeviceCode
LEFT JOIN dbo.dmDevice dv WITH (NOLOCK) ON x.DeviceCode = dv.DeviceCode
LEFT JOIN dbo.dmDeviceProduct p WITH (NOLOCK) ON dv.DeviceProductCode = p.DeviceProductCode
LEFT JOIN dbo.dmDeviceGroup g WITH (NOLOCK) ON dv.DeviceGroupCode = g.DeviceGroupCode
WHERE x.DeviceCode IS NOT NULL;";

    // MLS: labor hours aggregated per PO first so multi-rework-type rows don't inflate reclaim qty
    private const string MlsSql = @"
;WITH Production AS (
    SELECT h.DeviceCode, COUNT(DISTINCT d.SerialPaperNo) AS TotalLots,
        SUM(CAST(COALESCE(d.Qty, 0) AS DECIMAL(18,2))) AS QtyIn,
        SUM(CAST(COALESCE(d.QtyOut, 0) AS DECIMAL(18,2))) AS QtyOut
    FROM dbo.dmPChartHeader h WITH (NOLOCK)
    INNER JOIN dbo.dmPChartDetail d WITH (NOLOCK) ON h.PONumber = d.PONumber
    WHERE d.TransStatus = 'FNSH'
      AND d.FinishDate >= @StartDate AND d.FinishDate < DATEADD(DAY, 1, @EndDate)
      AND (h.POType IS NULL OR h.POType NOT IN ('RECLAIM', 'REWORK'))
    GROUP BY h.DeviceCode
),
PoLabor AS (
    SELECT PONumber, SUM(CAST(COALESCE(LaborHours, 0) AS DECIMAL(18,6))) AS LaborHours
    FROM dbo.dmPOReclaimLaborHours WITH (NOLOCK)
    GROUP BY PONumber
),
Reclaim AS (
    SELECT h.DeviceCode,
        SUM(CAST(COALESCE(d.Qty, 0) AS DECIMAL(18,2))) AS QtyReclaimIn,
        SUM(CAST(COALESCE(d.QtyOut, 0) AS DECIMAL(18,2))) AS QtyReclaimOut,
        SUM(COALESCE(d.Qty, 0) * l.LaborHours) AS ReworkHours,
        SUM(CASE WHEN h.POStatus = 'CLOSE' THEN COALESCE(d.Qty, 0) * l.LaborHours ELSE 0 END) AS ReclaimHours
    FROM dbo.dmPChartHeader h WITH (NOLOCK)
    INNER JOIN PoLabor l ON h.PONumber = l.PONumber
    INNER JOIN dbo.dmPChartDetail d WITH (NOLOCK) ON h.PONumber = d.PONumber
    WHERE h.POType = 'RECLAIM' AND d.TransStatus = 'FNSH'
      AND d.FinishDate >= @StartDate AND d.FinishDate < DATEADD(DAY, 1, @EndDate)
    GROUP BY h.DeviceCode
),
Devices AS (
    SELECT DeviceCode FROM Production UNION SELECT DeviceCode FROM Reclaim
)
SELECT
    x.DeviceCode, dv.DeviceName, dv.DeviceGroupCode, g.DeviceGroupName,
    sg.DeviceSubGroupName AS DeviceFamily,
    COALESCE(p.TotalLots, 0) AS TotalLots,
    COALESCE(p.QtyIn, 0) AS QtyIn,
    CAST(NULL AS DECIMAL(18,2)) AS QtyFeOut,
    COALESCE(p.QtyOut, 0) AS QtyOutFpy,
    COALESCE(p.QtyIn, 0) - COALESCE(p.QtyOut, 0) AS QtyDefect,
    CAST(0 AS DECIMAL(18,2)) AS QtyReworkIn,
    CAST(0 AS DECIMAL(18,2)) AS QtyReworkOut,
    CAST(0 AS DECIMAL(18,2)) AS QtyRetest,
    COALESCE(r.QtyReclaimIn, 0) AS QtyReclaimIn,
    COALESCE(r.QtyReclaimOut, 0) AS QtyReclaimOut,
    COALESCE(p.QtyOut, 0) + COALESCE(r.QtyReclaimOut, 0) AS QtyOutFinal,
    CAST(COALESCE(r.ReworkHours, 0) AS DECIMAL(18,4)) AS ReworkHours,
    CAST(COALESCE(r.ReclaimHours, 0) AS DECIMAL(18,4)) AS ReclaimHours
FROM Devices x
LEFT JOIN Production p ON x.DeviceCode = p.DeviceCode
LEFT JOIN Reclaim r ON x.DeviceCode = r.DeviceCode
LEFT JOIN dbo.dmDevice dv WITH (NOLOCK) ON x.DeviceCode = dv.DeviceCode
LEFT JOIN dbo.dmDeviceGroup g WITH (NOLOCK) ON dv.DeviceGroupCode = g.DeviceGroupCode
LEFT JOIN dbo.dmDeviceSubGroup sg WITH (NOLOCK) ON dv.DeviceSubGroupCode = sg.DeviceSubGroupCode
WHERE x.DeviceCode IS NOT NULL;";

    // OPTIC: FPY FG = BE Out / Qty In, final = BE Out + Rework Out
    private const string OpticSql = @"
;WITH ProductionLots AS (
    SELECT h.DeviceCode, d.SerialPaperNo,
        CAST(COALESCE(d.Qty, 0) AS DECIMAL(18,2)) AS QtyIn,
        CAST(COALESCE(d.QtyOut, 0) AS DECIMAL(18,2)) AS BEOut
    FROM dbo.dmPChartHeader h WITH (NOLOCK)
    INNER JOIN dbo.dmPChartDetail d WITH (NOLOCK) ON h.PONumber = d.PONumber
    WHERE h.POType = 'NORMAL' AND d.TransStatus = 'FNSH'
      AND d.FinishDate >= @StartDate AND d.FinishDate < DATEADD(DAY, 1, @EndDate)
      AND d.QtyOut > 0
),
LastFE AS (
    SELECT p.SerialPaperNo, p.DeviceCode, CAST(COALESCE(p.QuantityOut, 0) AS DECIMAL(18,2)) AS FEOut,
        ROW_NUMBER() OVER (PARTITION BY p.SerialPaperNo ORDER BY dp.Seq DESC, p.ID DESC) AS rn
    FROM dbo.dmPChart p WITH (NOLOCK)
    INNER JOIN dbo.dmDeviceProcess dp WITH (NOLOCK) ON p.DeviceCode = dp.DeviceCode AND p.ProcCode = dp.ProcCode
    INNER JOIN dbo.dmProcess pr WITH (NOLOCK) ON p.ProcCode = pr.ProcCode
    INNER JOIN ProductionLots pl ON p.SerialPaperNo = pl.SerialPaperNo AND p.DeviceCode = pl.DeviceCode
    WHERE pr.ProcAreaCode = 'CL_FL' AND p.Status = 'FNSH'
),
Production AS (
    SELECT pl.DeviceCode, COUNT(DISTINCT pl.SerialPaperNo) AS TotalLots,
        SUM(pl.QtyIn) AS QtyIn, SUM(COALESCE(fe.FEOut, 0)) AS FEOut, SUM(pl.BEOut) AS BEOut
    FROM ProductionLots pl
    LEFT JOIN LastFE fe ON pl.SerialPaperNo = fe.SerialPaperNo AND pl.DeviceCode = fe.DeviceCode AND fe.rn = 1
    GROUP BY pl.DeviceCode
),
Rework AS (
    SELECT h.DeviceCode,
        SUM(CAST(COALESCE(d.Qty, 0) AS DECIMAL(18,2))) AS ReworkIn,
        SUM(CAST(COALESCE(d.QtyOut, 0) AS DECIMAL(18,2))) AS ReworkOut
    FROM dbo.dmPChartHeader h WITH (NOLOCK)
    INNER JOIN dbo.dmPChartDetail d WITH (NOLOCK) ON h.PONumber = d.PONumber
    WHERE h.POType = 'REWORK' AND d.TransStatus = 'FNSH'
      AND d.FinishDate >= @StartDate AND d.FinishDate < DATEADD(DAY, 1, @EndDate)
    GROUP BY h.DeviceCode
),
Devices AS (
    SELECT DeviceCode FROM Production UNION SELECT DeviceCode FROM Rework
)
SELECT
    x.DeviceCode, dv.DeviceName, dv.DeviceGroupCode, g.DeviceGroupName,
    prod.DeviceProductName AS DeviceFamily,
    COALESCE(p.TotalLots, 0) AS TotalLots,
    COALESCE(p.QtyIn, 0) AS QtyIn,
    p.FEOut AS QtyFeOut,
    COALESCE(p.BEOut, 0) AS QtyOutFpy,
    COALESCE(p.QtyIn, 0) - COALESCE(p.BEOut, 0) AS QtyDefect,
    COALESCE(r.ReworkIn, 0) AS QtyReworkIn,
    COALESCE(r.ReworkOut, 0) AS QtyReworkOut,
    CAST(0 AS DECIMAL(18,2)) AS QtyRetest,
    CAST(0 AS DECIMAL(18,2)) AS QtyReclaimIn,
    CAST(0 AS DECIMAL(18,2)) AS QtyReclaimOut,
    COALESCE(p.BEOut, 0) + COALESCE(r.ReworkOut, 0) AS QtyOutFinal,
    CAST(NULL AS DECIMAL(18,4)) AS ReworkHours,
    CAST(NULL AS DECIMAL(18,4)) AS ReclaimHours
FROM Devices x
LEFT JOIN Production p ON x.DeviceCode = p.DeviceCode
LEFT JOIN Rework r ON x.DeviceCode = r.DeviceCode
LEFT JOIN dbo.dmDevice dv WITH (NOLOCK) ON x.DeviceCode = dv.DeviceCode
LEFT JOIN dbo.dmDeviceGroup g WITH (NOLOCK) ON dv.DeviceGroupCode = g.DeviceGroupCode
LEFT JOIN dbo.dmDeviceProduct prod WITH (NOLOCK) ON dv.DeviceProductCode = prod.DeviceProductCode
WHERE x.DeviceCode IS NOT NULL;";
}
