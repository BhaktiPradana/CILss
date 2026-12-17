using System;
using System.Data;
using System.Data.SqlClient;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using CISyncHub.Models;

namespace CISyncHub.Services;

public class MasterDataSyncService
{
    private readonly string _destConnStr;
    private readonly Action<string> _logger;

    public MasterDataSyncService(string destConnStr, Action<string> logger)
    {
        _destConnStr = destConnStr;
        _logger = logger;
    }

    // Syncs core master tables: CI_Product, CI_ProcessGroup, CI_Process, CI_DeviceProcess, CI_EmployeeGroup
    public async Task<SyncResult> SyncSourceAsync(SyncSourceConfig source, CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var result = new SyncResult { TaskName = "Master Data Sync", Division = source.Division };

        _logger("------------------------------------------------------------");
        _logger($"[START] Syncing Master Data (Product/Process/DeviceProcess/EmployeeGroup): {source.Division}...");

        try
        {
            int prodCnt = await SyncProductsAsync(source, cancellationToken);
            int pgCnt = await SyncProcessGroupsAsync(source, cancellationToken);
            int procCnt = await SyncProcessesAsync(source, cancellationToken);
            int dpCnt = await SyncDeviceProcessesAsync(source, cancellationToken);
            int empGrpCnt = await SyncEmployeeGroupsAsync(source, cancellationToken);

            result.RecordsExtracted = prodCnt + pgCnt + procCnt + dpCnt + empGrpCnt;
            result.RecordsUpserted = result.RecordsExtracted;
            result.Success = true;
            _logger($"✅ Master Data {source.Division}: Product={prodCnt:N0}, ProcGroup={pgCnt:N0}, Process={procCnt:N0}, DeviceProcess={dpCnt:N0}, EmpGroup={empGrpCnt:N0}.");
        }
        catch (Exception ex)
        {
            result.Success = false;
            result.ErrorMessage = ex.Message;
            _logger($"❌ Error syncing Master Data for {source.Division}: {ex.Message}");
        }
        finally
        {
            sw.Stop();
            result.Duration = sw.Elapsed;
            _logger($"[END] Master Data {source.Division} finished in {sw.Elapsed.TotalSeconds:F2}s.");
        }

        return result;
    }

    private async Task<int> SyncProductsAsync(SyncSourceConfig source, CancellationToken ct)
    {
        var dt = new DataTable();
        dt.Columns.Add("DeviceCode", typeof(string));
        dt.Columns.Add("DeviceName", typeof(string));
        dt.Columns.Add("DeviceGroupCode", typeof(string));

        const string sql = @"
IF OBJECT_ID('dmDevice', 'U') IS NOT NULL
BEGIN
    SELECT
        LTRIM(RTRIM(DeviceCode)) AS DeviceCode,
        COALESCE(NULLIF(LTRIM(RTRIM(DeviceName)), ''), LTRIM(RTRIM(DeviceCode))) AS DeviceName,
        NULLIF(LTRIM(RTRIM(DeviceGroupCode)), '') AS DeviceGroupCode
    FROM dmDevice WITH (NOLOCK)
    WHERE DeviceCode IS NOT NULL AND LTRIM(RTRIM(DeviceCode)) <> '';
END";

        using (var conn = new SqlConnection(source.ConnectionString))
        {
            await conn.OpenAsync(ct);
            using var cmd = new SqlCommand(sql, conn) { CommandTimeout = 180 };
            using var rdr = await cmd.ExecuteReaderAsync(ct);
            while (await rdr.ReadAsync(ct))
            {
                dt.Rows.Add(
                    rdr.GetString(0),
                    rdr.GetString(1),
                    rdr.IsDBNull(2) ? (object)DBNull.Value : rdr.GetString(2));
            }
        }

        if (dt.Rows.Count == 0) return 0;

        using var dest = new SqlConnection(_destConnStr);
        await dest.OpenAsync(ct);
        await BulkMergeAsync(dest, dt,
            @"CREATE TABLE #Stage_Product (DeviceCode NVARCHAR(100) NOT NULL, DeviceName NVARCHAR(400) NULL, DeviceGroupCode NVARCHAR(100) NULL);",
            @"
IF EXISTS (SELECT * FROM sys.tables WHERE name = 'CI_Product' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    ALTER TABLE [dbo].[CI_Product] NOCHECK CONSTRAINT ALL;
    ;WITH Dedup AS (
        SELECT DeviceCode, DeviceName, DeviceGroupCode,
               ROW_NUMBER() OVER (PARTITION BY DeviceCode ORDER BY CASE WHEN DeviceGroupCode IS NOT NULL THEN 0 ELSE 1 END) AS rn
        FROM #Stage_Product
    )
    MERGE INTO [dbo].[CI_Product] AS t
    USING (SELECT * FROM Dedup WHERE rn = 1) AS s
    ON t.DeviceCode = s.DeviceCode
    WHEN MATCHED THEN
        UPDATE SET
            t.DeviceName = COALESCE(NULLIF(s.DeviceName, ''), t.DeviceName),
            t.DeviceGroupCode = COALESCE(NULLIF(s.DeviceGroupCode, ''), t.DeviceGroupCode)
    WHEN NOT MATCHED THEN
        INSERT (DeviceCode, DeviceName, DeviceGroupCode)
        VALUES (s.DeviceCode, s.DeviceName, s.DeviceGroupCode);
END;
DROP TABLE #Stage_Product;",
            "#Stage_Product", ct);

        return dt.Rows.Count;
    }

    private async Task<int> SyncProcessGroupsAsync(SyncSourceConfig source, CancellationToken ct)
    {
        var dt = new DataTable();
        dt.Columns.Add("ProcGroupCode", typeof(string));
        dt.Columns.Add("ProcGroupName", typeof(string));
        dt.Columns.Add("ProcessAreaCode", typeof(string));

        using (var conn = new SqlConnection(source.ConnectionString))
        {
            await conn.OpenAsync(ct);
            var cols = await SourceSchemaHelper.GetTableColumnsAsync(conn, "dmProcessGroup", ct);
            if (!cols.Contains("ProcGroupCode")) return 0;

            string nameExpr = cols.Contains("ProcGroupName")
                ? "COALESCE(NULLIF(LTRIM(RTRIM(ProcGroupName)), ''), LTRIM(RTRIM(ProcGroupCode)))"
                : "LTRIM(RTRIM(ProcGroupCode))";
            string areaExpr = SourceSchemaHelper.CoalesceStringCols(cols, "", source.Division, "ProcessAreaCode", "ProcAreaCode", "Area");

            string sql = $@"
SELECT
    LTRIM(RTRIM(ProcGroupCode)) AS ProcGroupCode,
    {nameExpr} AS ProcGroupName,
    {areaExpr} AS ProcessAreaCode
FROM dmProcessGroup WITH (NOLOCK)
WHERE ProcGroupCode IS NOT NULL AND LTRIM(RTRIM(ProcGroupCode)) <> '';";

            using var cmd = new SqlCommand(sql, conn) { CommandTimeout = 120 };
            using var rdr = await cmd.ExecuteReaderAsync(ct);
            while (await rdr.ReadAsync(ct))
            {
                dt.Rows.Add(rdr.GetString(0), rdr.GetString(1), rdr.IsDBNull(2) ? source.Division : rdr.GetString(2));
            }
        }

        if (dt.Rows.Count == 0) return 0;

        using var dest = new SqlConnection(_destConnStr);
        await dest.OpenAsync(ct);
        await BulkMergeAsync(dest, dt,
            @"CREATE TABLE #Stage_ProcGroup (ProcGroupCode NVARCHAR(100) NOT NULL, ProcGroupName NVARCHAR(400) NULL, ProcessAreaCode NVARCHAR(100) NULL);",
            @"
IF EXISTS (SELECT * FROM sys.tables WHERE name = 'CI_ProcessGroup' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    ;WITH Dedup AS (
        SELECT ProcGroupCode, ProcGroupName, ProcessAreaCode,
               ROW_NUMBER() OVER (PARTITION BY ProcGroupCode ORDER BY ProcGroupCode) AS rn
        FROM #Stage_ProcGroup
    )
    MERGE INTO [dbo].[CI_ProcessGroup] AS t
    USING (SELECT * FROM Dedup WHERE rn = 1) AS s
    ON t.ProcGroupCode = s.ProcGroupCode
    WHEN MATCHED THEN
        UPDATE SET
            t.ProcGroupName = COALESCE(NULLIF(s.ProcGroupName, ''), t.ProcGroupName),
            t.ProcessAreaCode = COALESCE(NULLIF(s.ProcessAreaCode, ''), t.ProcessAreaCode)
    WHEN NOT MATCHED THEN
        INSERT (ProcGroupCode, ProcGroupName, ProcessAreaCode)
        VALUES (s.ProcGroupCode, s.ProcGroupName, s.ProcessAreaCode);
END;
DROP TABLE #Stage_ProcGroup;",
            "#Stage_ProcGroup", ct);

        return dt.Rows.Count;
    }

    private async Task<int> SyncProcessesAsync(SyncSourceConfig source, CancellationToken ct)
    {
        var dt = new DataTable();
        dt.Columns.Add("ProcCode", typeof(string));
        dt.Columns.Add("ProcName", typeof(string));
        dt.Columns.Add("ProcSeq", typeof(int));
        dt.Columns.Add("ProcGroupCode", typeof(string));
        dt.Columns.Add("Area", typeof(string));

        using (var conn = new SqlConnection(source.ConnectionString))
        {
            await conn.OpenAsync(ct);
            var cols = await SourceSchemaHelper.GetTableColumnsAsync(conn, "dmProcess", ct);
            if (!cols.Contains("ProcCode")) return 0;

            string nameExpr = cols.Contains("ProcName")
                ? "COALESCE(NULLIF(LTRIM(RTRIM(ProcName)), ''), LTRIM(RTRIM(ProcCode)))"
                : "LTRIM(RTRIM(ProcCode))";
            string seqExpr = cols.Contains("ProcSeq") ? "ISNULL(ProcSeq, 0)" : "CAST(0 AS INT)";
            string groupExpr = cols.Contains("ProcGroupCode") ? "NULLIF(LTRIM(RTRIM(ProcGroupCode)), '')" : "CAST(NULL AS NVARCHAR(100))";
            string areaExpr = SourceSchemaHelper.CoalesceStringCols(cols, "", source.Division, "Area", "ProcAreaCode");

            string sql = $@"
SELECT
    LTRIM(RTRIM(ProcCode)) AS ProcCode,
    {nameExpr} AS ProcName,
    {seqExpr} AS ProcSeq,
    {groupExpr} AS ProcGroupCode,
    {areaExpr} AS Area
FROM dmProcess WITH (NOLOCK)
WHERE ProcCode IS NOT NULL AND LTRIM(RTRIM(ProcCode)) <> '';";

            using var cmd = new SqlCommand(sql, conn) { CommandTimeout = 120 };
            using var rdr = await cmd.ExecuteReaderAsync(ct);
            while (await rdr.ReadAsync(ct))
            {
                dt.Rows.Add(
                    rdr.GetString(0),
                    rdr.GetString(1),
                    rdr.IsDBNull(2) ? 0 : Convert.ToInt32(rdr.GetValue(2)),
                    rdr.IsDBNull(3) ? (object)DBNull.Value : rdr.GetString(3),
                    rdr.IsDBNull(4) ? source.Division : rdr.GetString(4));
            }
        }

        if (dt.Rows.Count == 0) return 0;

        using var dest = new SqlConnection(_destConnStr);
        await dest.OpenAsync(ct);
        await BulkMergeAsync(dest, dt,
            @"CREATE TABLE #Stage_Process (ProcCode NVARCHAR(100) NOT NULL, ProcName NVARCHAR(400) NULL, ProcSeq INT NULL, ProcGroupCode NVARCHAR(100) NULL, Area NVARCHAR(100) NULL);",
            @"
IF EXISTS (SELECT * FROM sys.tables WHERE name = 'CI_Process' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    ALTER TABLE [dbo].[CI_Process] NOCHECK CONSTRAINT ALL;
    ;WITH Dedup AS (
        SELECT ProcCode, ProcName, ProcSeq, ProcGroupCode, Area,
               ROW_NUMBER() OVER (PARTITION BY ProcCode ORDER BY ProcSeq ASC) AS rn
        FROM #Stage_Process
    )
    MERGE INTO [dbo].[CI_Process] AS t
    USING (SELECT * FROM Dedup WHERE rn = 1) AS s
    ON t.ProcCode = s.ProcCode
    WHEN MATCHED THEN
        UPDATE SET
            t.ProcName = COALESCE(NULLIF(s.ProcName, ''), t.ProcName),
            t.ProcSeq = CASE WHEN s.ProcSeq > 0 THEN s.ProcSeq ELSE t.ProcSeq END,
            t.ProcGroupCode = COALESCE(NULLIF(s.ProcGroupCode, ''), t.ProcGroupCode),
            t.Area = COALESCE(NULLIF(s.Area, ''), t.Area)
    WHEN NOT MATCHED THEN
        INSERT (ProcCode, ProcName, ProcSeq, ProcGroupCode, Area)
        VALUES (s.ProcCode, s.ProcName, s.ProcSeq, s.ProcGroupCode, s.Area);
END;
DROP TABLE #Stage_Process;",
            "#Stage_Process", ct);

        return dt.Rows.Count;
    }

    private async Task<int> SyncDeviceProcessesAsync(SyncSourceConfig source, CancellationToken ct)
    {
        var dt = new DataTable();
        dt.Columns.Add("DeviceCode", typeof(string));
        dt.Columns.Add("Seq", typeof(int));
        dt.Columns.Add("ProcCode", typeof(string));
        dt.Columns.Add("LaborHour", typeof(double));
        dt.Columns.Add("LimitReject", typeof(double));
        dt.Columns.Add("TAKTTime", typeof(double));
        dt.Columns.Add("MachineHour", typeof(double));
        dt.Columns.Add("ScrapCostYield", typeof(double));

        using (var conn = new SqlConnection(source.ConnectionString))
        {
            await conn.OpenAsync(ct);
            var cols = await SourceSchemaHelper.GetTableColumnsAsync(conn, "dmDeviceProcess", ct);
            if (!cols.Contains("DeviceCode") || !cols.Contains("ProcCode")) return 0;

            string seqExpr = cols.Contains("Seq") ? "Seq" : "CAST(0 AS INT)";
            string laborExpr = cols.Contains("LaborHour") ? "CAST(ISNULL(LaborHour, 0) AS FLOAT)" : "CAST(0 AS FLOAT)";
            string limitExpr = cols.Contains("LimitReject") ? "CAST(LimitReject AS FLOAT)" : "CAST(NULL AS FLOAT)";
            string taktExpr = cols.Contains("TAKTTime") ? "CAST(TAKTTime AS FLOAT)" : "CAST(NULL AS FLOAT)";
            string machExpr = cols.Contains("MachineHour") ? "CAST(MachineHour AS FLOAT)" : "CAST(NULL AS FLOAT)";
            string scrapExpr = cols.Contains("ScrapCostYield") ? "CAST(ScrapCostYield AS FLOAT)" : "CAST(NULL AS FLOAT)";

            string sql = $@"
SELECT
    LTRIM(RTRIM(DeviceCode)) AS DeviceCode,
    {seqExpr} AS Seq,
    LTRIM(RTRIM(ProcCode)) AS ProcCode,
    {laborExpr} AS LaborHour,
    {limitExpr} AS LimitReject,
    {taktExpr} AS TAKTTime,
    {machExpr} AS MachineHour,
    {scrapExpr} AS ScrapCostYield
FROM dmDeviceProcess WITH (NOLOCK)
WHERE DeviceCode IS NOT NULL AND LTRIM(RTRIM(DeviceCode)) <> ''
  AND ProcCode IS NOT NULL AND LTRIM(RTRIM(ProcCode)) <> '';";

            using var cmd = new SqlCommand(sql, conn) { CommandTimeout = 240 };
            using var rdr = await cmd.ExecuteReaderAsync(ct);
            while (await rdr.ReadAsync(ct))
            {
                dt.Rows.Add(
                    rdr.GetString(0),
                    Convert.ToInt32(rdr.GetValue(1)),
                    rdr.GetString(2),
                    rdr.IsDBNull(3) ? 0.0 : Convert.ToDouble(rdr.GetValue(3)),
                    rdr.IsDBNull(4) ? (object)DBNull.Value : Convert.ToDouble(rdr.GetValue(4)),
                    rdr.IsDBNull(5) ? (object)DBNull.Value : Convert.ToDouble(rdr.GetValue(5)),
                    rdr.IsDBNull(6) ? (object)DBNull.Value : Convert.ToDouble(rdr.GetValue(6)),
                    rdr.IsDBNull(7) ? (object)DBNull.Value : Convert.ToDouble(rdr.GetValue(7)));
            }
        }

        if (dt.Rows.Count == 0) return 0;

        using var dest = new SqlConnection(_destConnStr);
        await dest.OpenAsync(ct);
        await BulkMergeAsync(dest, dt,
            @"CREATE TABLE #Stage_DevProc (
                DeviceCode NVARCHAR(100) NOT NULL, Seq INT NOT NULL, ProcCode NVARCHAR(100) NOT NULL,
                LaborHour FLOAT NOT NULL, LimitReject FLOAT NULL, TAKTTime FLOAT NULL,
                MachineHour FLOAT NULL, ScrapCostYield FLOAT NULL);",
            @"
IF EXISTS (SELECT * FROM sys.tables WHERE name = 'CI_DeviceProcess' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    ALTER TABLE [dbo].[CI_DeviceProcess] NOCHECK CONSTRAINT ALL;
    ;WITH Dedup AS (
        SELECT *, ROW_NUMBER() OVER (PARTITION BY DeviceCode, Seq ORDER BY ProcCode) AS rn
        FROM #Stage_DevProc
    )
    MERGE INTO [dbo].[CI_DeviceProcess] AS t
    USING (SELECT * FROM Dedup WHERE rn = 1) AS s
    ON t.DeviceCode = s.DeviceCode AND t.Seq = s.Seq
    WHEN MATCHED THEN
        UPDATE SET
            t.ProcCode = s.ProcCode,
            t.LaborHour = CASE WHEN s.LaborHour > 0 THEN s.LaborHour ELSE t.LaborHour END,
            t.LimitReject = COALESCE(s.LimitReject, t.LimitReject),
            t.TAKTTime = COALESCE(s.TAKTTime, t.TAKTTime),
            t.MachineHour = COALESCE(s.MachineHour, t.MachineHour),
            t.ScrapCostYield = COALESCE(s.ScrapCostYield, t.ScrapCostYield)
    WHEN NOT MATCHED THEN
        INSERT (DeviceCode, Seq, ProcCode, LaborHour, LimitReject, TAKTTime, MachineHour, ScrapCostYield)
        VALUES (s.DeviceCode, s.Seq, s.ProcCode, s.LaborHour, s.LimitReject, s.TAKTTime, s.MachineHour, s.ScrapCostYield);
END;
DROP TABLE #Stage_DevProc;",
            "#Stage_DevProc", ct);

        return dt.Rows.Count;
    }

    private async Task<int> SyncEmployeeGroupsAsync(SyncSourceConfig source, CancellationToken ct)
    {
        var dt = new DataTable();
        dt.Columns.Add("BadgeID", typeof(string));
        dt.Columns.Add("Name", typeof(string));
        dt.Columns.Add("workGroup", typeof(string));
        dt.Columns.Add("DeptCode", typeof(string));
        dt.Columns.Add("AreaCode", typeof(string));

        using (var conn = new SqlConnection(source.ConnectionString))
        {
            await conn.OpenAsync(ct);
            var cols = await SourceSchemaHelper.GetTableColumnsAsync(conn, "dmEmployee", ct);
            if (!cols.Contains("BadgeID")) return 0;

            string nameExpr = cols.Contains("Name")
                ? "COALESCE(NULLIF(LTRIM(RTRIM(Name)), ''), LTRIM(RTRIM(BadgeID)))"
                : "LTRIM(RTRIM(BadgeID))";
            string wgExpr = cols.Contains("WorkGroup") ? "NULLIF(LTRIM(RTRIM(WorkGroup)), '')" : "CAST(NULL AS NVARCHAR(100))";
            string deptExpr = SourceSchemaHelper.CoalesceStringCols(cols, "", source.Division, "DeptCode");
            string areaExpr = SourceSchemaHelper.CoalesceStringCols(cols, "", source.Division, "AreaCode");

            string sql = $@"
SELECT
    LTRIM(RTRIM(BadgeID)) AS BadgeID,
    {nameExpr} AS Name,
    {wgExpr} AS workGroup,
    {deptExpr} AS DeptCode,
    {areaExpr} AS AreaCode
FROM dmEmployee WITH (NOLOCK)
WHERE BadgeID IS NOT NULL AND LTRIM(RTRIM(BadgeID)) <> '';";

            using var cmd = new SqlCommand(sql, conn) { CommandTimeout = 120 };
            using var rdr = await cmd.ExecuteReaderAsync(ct);
            while (await rdr.ReadAsync(ct))
            {
                dt.Rows.Add(
                    rdr.GetString(0),
                    rdr.GetString(1),
                    rdr.IsDBNull(2) ? (object)DBNull.Value : rdr.GetString(2),
                    rdr.IsDBNull(3) ? source.Division : rdr.GetString(3),
                    rdr.IsDBNull(4) ? source.Division : rdr.GetString(4));
            }
        }

        if (dt.Rows.Count == 0) return 0;

        using var dest = new SqlConnection(_destConnStr);
        await dest.OpenAsync(ct);
        await BulkMergeAsync(dest, dt,
            @"CREATE TABLE #Stage_EmpGrp (BadgeID VARCHAR(50) NOT NULL, Name VARCHAR(150) NULL, workGroup VARCHAR(100) NULL, DeptCode VARCHAR(50) NULL, AreaCode VARCHAR(50) NULL);",
            @"
IF EXISTS (SELECT * FROM sys.tables WHERE name = 'CI_EmployeeGroup' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    ;WITH Dedup AS (
        SELECT *, ROW_NUMBER() OVER (PARTITION BY BadgeID ORDER BY CASE WHEN DeptCode IS NOT NULL THEN 0 ELSE 1 END) AS rn
        FROM #Stage_EmpGrp
    )
    MERGE INTO [dbo].[CI_EmployeeGroup] AS t
    USING (SELECT * FROM Dedup WHERE rn = 1) AS s
    ON LTRIM(RTRIM(t.BadgeID)) = s.BadgeID
    WHEN MATCHED THEN
        UPDATE SET
            t.Name = COALESCE(NULLIF(s.Name, ''), t.Name),
            t.workGroup = COALESCE(NULLIF(s.workGroup, ''), t.workGroup),
            t.DeptCode = COALESCE(NULLIF(s.DeptCode, ''), t.DeptCode),
            t.AreaCode = COALESCE(NULLIF(s.AreaCode, ''), t.AreaCode)
    WHEN NOT MATCHED THEN
        INSERT (BadgeID, Name, workGroup, DeptCode, AreaCode)
        VALUES (s.BadgeID, s.Name, s.workGroup, s.DeptCode, s.AreaCode);
END;
DROP TABLE #Stage_EmpGrp;",
            "#Stage_EmpGrp", ct);

        return dt.Rows.Count;
    }

    private static async Task BulkMergeAsync(
        SqlConnection dest,
        DataTable dt,
        string createStageSql,
        string mergeSql,
        string stageTableName,
        CancellationToken ct)
    {
        using (var cmdCreate = new SqlCommand(createStageSql, dest) { CommandTimeout = 120 })
        {
            await cmdCreate.ExecuteNonQueryAsync(ct);
        }

        using (var bcp = new SqlBulkCopy(dest, SqlBulkCopyOptions.Default, null))
        {
            bcp.DestinationTableName = stageTableName;
            bcp.BulkCopyTimeout = 300;
            bcp.BatchSize = 5000;
            foreach (DataColumn col in dt.Columns)
            {
                bcp.ColumnMappings.Add(col.ColumnName, col.ColumnName);
            }
            await bcp.WriteToServerAsync(dt, ct);
        }

        using (var cmdMerge = new SqlCommand(mergeSql, dest) { CommandTimeout = 300 })
        {
            await cmdMerge.ExecuteNonQueryAsync(ct);
        }
    }
}
