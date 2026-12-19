using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using CISyncHub.Models;

namespace CISyncHub.Services;

public class MachinesProcessSyncService
{
    private readonly string _destConnStr;
    private readonly Action<string> _logger;

    public MachinesProcessSyncService(string destConnStr, Action<string> logger)
    {
        _destConnStr = destConnStr;
        _logger = logger;
    }

    public async Task EnsureDestinationTableExistsAsync(CancellationToken cancellationToken = default)
    {
        _logger("Checking destination tables [dbo].[CI_MachinesProcess] and [dbo].[CI_MachineWorkCell] in CI_LSS...");
        const string ddl = @"
IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'CI_MachineWorkCell' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE [dbo].[CI_MachineWorkCell] (
        [WorkCellCode]     NVARCHAR(50)  NOT NULL,
        [Division]         NVARCHAR(50)  NOT NULL,
        [WorkCellName]     NVARCHAR(100) NOT NULL,
        [Area]             NVARCHAR(50)  NULL,
        [LastSyncDate]     DATETIME      NOT NULL DEFAULT (GETDATE()),
        CONSTRAINT [PK_CI_MachineWorkCell] PRIMARY KEY CLUSTERED ([WorkCellCode] ASC, [Division] ASC)
    );

    CREATE NONCLUSTERED INDEX [IX_CI_MachineWorkCell_Division]
        ON [dbo].[CI_MachineWorkCell] ([Division] ASC);
END;

IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'CI_MachinesProcess' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE [dbo].[CI_MachinesProcess] (
        [MachCode]         NVARCHAR(50)   NOT NULL,
        [ProcCode]         NVARCHAR(50)   NOT NULL,
        [WorkCellCode]     NVARCHAR(50)   NULL,
        [CurrentCount]     INT            NULL,
        [MaxCount]         INT            NULL,
        [Division]         NVARCHAR(50)   NULL,
        [LastSyncDate]     DATETIME       NOT NULL DEFAULT (GETDATE()),
        CONSTRAINT [PK_CI_MachinesProcess] PRIMARY KEY CLUSTERED ([MachCode] ASC, [ProcCode] ASC)
    );
END
ELSE
BEGIN
    IF NOT EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID('dbo.CI_MachinesProcess') AND name = 'WorkCellCode')
        ALTER TABLE [dbo].[CI_MachinesProcess] ADD [WorkCellCode] NVARCHAR(50) NULL;

    IF NOT EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID('dbo.CI_MachinesProcess') AND name = 'Division')
        ALTER TABLE [dbo].[CI_MachinesProcess] ADD [Division] NVARCHAR(50) NULL;

    IF NOT EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID('dbo.CI_MachinesProcess') AND name = 'CurrentCount')
        ALTER TABLE [dbo].[CI_MachinesProcess] ADD [CurrentCount] INT NULL;

    IF NOT EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID('dbo.CI_MachinesProcess') AND name = 'MaxCount')
        ALTER TABLE [dbo].[CI_MachinesProcess] ADD [MaxCount] INT NULL;

    IF NOT EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID('dbo.CI_MachinesProcess') AND name = 'LastSyncDate')
        ALTER TABLE [dbo].[CI_MachinesProcess] ADD [LastSyncDate] DATETIME NOT NULL DEFAULT (GETDATE());
END

IF EXISTS (SELECT * FROM sys.tables WHERE name = 'MasterMachines' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    IF NOT EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID('dbo.MasterMachines') AND name = 'WorkCellCode')
        ALTER TABLE [dbo].[MasterMachines] ADD [WorkCellCode] NVARCHAR(50) NULL;

    IF NOT EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID('dbo.MasterMachines') AND name = 'MachStatus')
        ALTER TABLE [dbo].[MasterMachines] ADD [MachStatus] NVARCHAR(20) NULL;
END

IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'IX_CI_MachinesProcess_ProcCode' AND object_id = OBJECT_ID('dbo.CI_MachinesProcess'))
BEGIN
    CREATE NONCLUSTERED INDEX [IX_CI_MachinesProcess_ProcCode] ON [dbo].[CI_MachinesProcess] ([ProcCode] ASC);
END;

IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'IX_CI_MachinesProcess_MachCode' AND object_id = OBJECT_ID('dbo.CI_MachinesProcess'))
BEGIN
    CREATE NONCLUSTERED INDEX [IX_CI_MachinesProcess_MachCode] ON [dbo].[CI_MachinesProcess] ([MachCode] ASC);
END;
";

        using var conn = new SqlConnection(_destConnStr);
        await conn.OpenAsync(cancellationToken);
        using var cmd = new SqlCommand(ddl, conn);
        cmd.CommandTimeout = 120;
        await cmd.ExecuteNonQueryAsync(cancellationToken);
        _logger("✅ Tables [dbo].[CI_MachinesProcess] and [dbo].[CI_MachineWorkCell] verified.");
    }

    public async Task<SyncResult> SyncSourceAsync(
        SyncSourceConfig source,
        CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var result = new SyncResult { TaskName = "Machine Matrix Sync", Division = source.Division };

        _logger($"------------------------------------------------------------");
        _logger($"[START] Syncing Machine Matrix & WorkCells: {source.Division} ({source.Name})...");
        _logger($"Source: {source.ServerName} -> DB: {source.DatabaseName}");

        try
        {

            int workCellsSynced = await SyncWorkCellsAsync(source, cancellationToken);
            if (workCellsSynced > 0)
            {
                _logger($"Synced {workCellsSynced:N0} WorkCells (with Area) from {source.Division}.");
            }

            int machinesSynced = await SyncMasterMachinesAsync(source, cancellationToken);
            if (machinesSynced > 0)
            {
                _logger($"Synced {machinesSynced:N0} MasterMachines records from {source.Division}.");
            }

            var dt = await ExtractMachinesProcessDataAsync(source, cancellationToken);
            result.RecordsExtracted = dt.Rows.Count;
            _logger($"Extracted {result.RecordsExtracted:N0} machine-process matrix records from {source.Division}.");

            if (result.RecordsExtracted == 0)
            {
                _logger($"ℹ️ No machine-process records found for division {source.Division}.");
                result.Success = true;
                sw.Stop();
                result.Duration = sw.Elapsed;
                return result;
            }

            result.RecordsUpserted = await UpsertToDestinationAsync(source.Division, dt, cancellationToken);
            _logger($"✅ Successfully upserted {result.RecordsUpserted:N0} records into [dbo].[CI_MachinesProcess] ({source.Division}).");

            result.Success = true;
        }
        catch (Exception ex)
        {
            result.Success = false;
            result.ErrorMessage = ex.Message;
            _logger($"❌ Error syncing Machine Matrix for {source.Division}: {ex.Message}");
        }
        finally
        {
            sw.Stop();
            result.Duration = sw.Elapsed;
            _logger($"[END] Division: {source.Division} finished in {sw.Elapsed.TotalSeconds:F2}s.");
        }

        return result;
    }

    // Sync WorkCells with runtime schema detection across AIS/MLS/OPTIC
    private async Task<int> SyncWorkCellsAsync(
        SyncSourceConfig source,
        CancellationToken cancellationToken)
    {
        try
        {
            var dt = new DataTable();
            dt.Columns.Add("WorkCellCode", typeof(string));
            dt.Columns.Add("Division", typeof(string));
            dt.Columns.Add("WorkCellName", typeof(string));
            dt.Columns.Add("Area", typeof(string));

            using (var conn = new SqlConnection(source.ConnectionString))
            {
                await conn.OpenAsync(cancellationToken);
                var wcCols = await SourceSchemaHelper.GetTableColumnsAsync(conn, "dmMachineWorkCell", cancellationToken);
                if (!wcCols.Contains("WorkCellCode")) return 0;

                var machCols = await SourceSchemaHelper.GetTableColumnsAsync(conn, "dmMachines", cancellationToken);
                bool hasMachWc = machCols.Contains("MachWorkCellCode");
                string machAreaExpr = SourceSchemaHelper.CoalesceStringCols(machCols, "", null, "Area", "MachAreaCode");

                var areaCandidates = new List<string>();
                if (wcCols.Contains("MachAreaCode")) areaCandidates.Add("NULLIF(LTRIM(RTRIM(wc.MachAreaCode)), '')");
                if (wcCols.Contains("Area")) areaCandidates.Add("NULLIF(LTRIM(RTRIM(wc.Area)), '')");
                if (hasMachWc && (machCols.Contains("Area") || machCols.Contains("MachAreaCode"))) areaCandidates.Add("mArea.Area");
                if (wcCols.Contains("LotCode")) areaCandidates.Add("NULLIF(LTRIM(RTRIM(wc.LotCode)), '')");
                areaCandidates.Add($"'{source.Division.Replace("'", "''")}'");

                string wcAreaExpr = areaCandidates.Count == 1
                    ? areaCandidates[0]
                    : $"COALESCE({string.Join(", ", areaCandidates)})";
                string wcNameExpr = wcCols.Contains("WorkCellName")
                    ? "LTRIM(RTRIM(ISNULL(wc.WorkCellName, wc.WorkCellCode)))"
                    : "LTRIM(RTRIM(wc.WorkCellCode))";

                string cteAndJoin = hasMachWc && (machCols.Contains("Area") || machCols.Contains("MachAreaCode"))
                    ? $@";WITH MachArea AS (
    SELECT
        LTRIM(RTRIM(MachWorkCellCode)) AS WorkCellCode,
        MIN({machAreaExpr}) AS Area
    FROM dmMachines WITH (NOLOCK)
    WHERE ISNULL(LTRIM(RTRIM(MachWorkCellCode)), '') <> ''
    GROUP BY LTRIM(RTRIM(MachWorkCellCode))
)
SELECT
    LTRIM(RTRIM(ISNULL(wc.WorkCellCode, ''))) AS WorkCellCode,
    {wcNameExpr} AS WorkCellName,
    {wcAreaExpr} AS Area
FROM dmMachineWorkCell wc WITH (NOLOCK)
LEFT JOIN MachArea mArea ON LTRIM(RTRIM(wc.WorkCellCode)) = mArea.WorkCellCode
WHERE wc.WorkCellCode IS NOT NULL AND LTRIM(RTRIM(wc.WorkCellCode)) <> '';"
                    : $@"SELECT
    LTRIM(RTRIM(ISNULL(wc.WorkCellCode, ''))) AS WorkCellCode,
    {wcNameExpr} AS WorkCellName,
    {wcAreaExpr} AS Area
FROM dmMachineWorkCell wc WITH (NOLOCK)
WHERE wc.WorkCellCode IS NOT NULL AND LTRIM(RTRIM(wc.WorkCellCode)) <> '';";

                using var cmd = new SqlCommand(cteAndJoin, conn);
                cmd.CommandTimeout = 120;
                using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    string code = reader.GetString(0);
                    string name = reader.GetString(1);
                    string area = reader.IsDBNull(2) ? source.Division : reader.GetString(2);
                    dt.Rows.Add(code, source.Division, name, area);
                }
            }

            if (dt.Rows.Count == 0) return 0;

            using (var destConn = new SqlConnection(_destConnStr))
            {
                await destConn.OpenAsync(cancellationToken);
                const string createTemp = @"
CREATE TABLE #Stage_WorkCells (
    [WorkCellCode] NVARCHAR(50)  NOT NULL,
    [Division]     NVARCHAR(50)  NOT NULL,
    [WorkCellName] NVARCHAR(100) NOT NULL,
    [Area]         NVARCHAR(50)  NULL
);";
                using (var cmdTemp = new SqlCommand(createTemp, destConn))
                {
                    await cmdTemp.ExecuteNonQueryAsync(cancellationToken);
                }

                using (var bcp = new SqlBulkCopy(destConn))
                {
                    bcp.DestinationTableName = "#Stage_WorkCells";
                    bcp.ColumnMappings.Add("WorkCellCode", "WorkCellCode");
                    bcp.ColumnMappings.Add("Division", "Division");
                    bcp.ColumnMappings.Add("WorkCellName", "WorkCellName");
                    bcp.ColumnMappings.Add("Area", "Area");
                    await bcp.WriteToServerAsync(dt, cancellationToken);
                }

                const string mergeSql = @"
MERGE INTO [dbo].[CI_MachineWorkCell] AS target
USING #Stage_WorkCells AS src
ON (target.WorkCellCode = src.WorkCellCode AND target.Division = src.Division)
WHEN MATCHED THEN
    UPDATE SET
        target.WorkCellName = src.WorkCellName,
        target.Area = src.Area,
        target.LastSyncDate = GETDATE()
WHEN NOT MATCHED THEN
    INSERT (WorkCellCode, Division, WorkCellName, Area, LastSyncDate)
    VALUES (src.WorkCellCode, src.Division, src.WorkCellName, src.Area, GETDATE());

DROP TABLE #Stage_WorkCells;";
                using var cmdMerge = new SqlCommand(mergeSql, destConn);
                cmdMerge.CommandTimeout = 120;
                return await cmdMerge.ExecuteNonQueryAsync(cancellationToken);
            }
        }
        catch (Exception ex)
        {
            _logger($"⚠️ Warning syncing WorkCells for {source.Division}: {ex.Message}");
            return 0;
        }
    }

    // Full upsert dmMachines -> MasterMachines (MachName, Area, WorkCellCode, MachStatus)
    private async Task<int> SyncMasterMachinesAsync(
        SyncSourceConfig source,
        CancellationToken cancellationToken)
    {
        try
        {
            var dt = new DataTable();
            dt.Columns.Add("MachCode", typeof(string));
            dt.Columns.Add("MachName", typeof(string));
            dt.Columns.Add("Area", typeof(string));
            dt.Columns.Add("WorkCellCode", typeof(string));
            dt.Columns.Add("MachStatus", typeof(string));

            using (var conn = new SqlConnection(source.ConnectionString))
            {
                await conn.OpenAsync(cancellationToken);
                var cols = await SourceSchemaHelper.GetTableColumnsAsync(conn, "dmMachines", cancellationToken);
                if (!cols.Contains("MachCode")) return 0;

                string nameExpr = cols.Contains("MachName")
                    ? "COALESCE(NULLIF(LTRIM(RTRIM(MachName)), ''), LTRIM(RTRIM(MachCode)))"
                    : "LTRIM(RTRIM(MachCode))";
                string areaExpr = SourceSchemaHelper.CoalesceStringCols(cols, "", source.Division, "Area", "MachAreaCode");
                string wcExpr = cols.Contains("MachWorkCellCode") ? "NULLIF(LTRIM(RTRIM(MachWorkCellCode)), '')" : "CAST(NULL AS NVARCHAR(100))";
                string statusExpr = cols.Contains("MachStatus") ? "NULLIF(UPPER(LTRIM(RTRIM(MachStatus))), '')" : "CAST(NULL AS NVARCHAR(20))";

                string sql = $@"
SELECT
    LTRIM(RTRIM(MachCode)) AS MachCode,
    {nameExpr} AS MachName,
    {areaExpr} AS Area,
    {wcExpr} AS WorkCellCode,
    {statusExpr} AS MachStatus
FROM dmMachines WITH (NOLOCK)
WHERE MachCode IS NOT NULL AND LTRIM(RTRIM(MachCode)) <> '';";

                using var cmd = new SqlCommand(sql, conn);
                cmd.CommandTimeout = 120;
                using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    string code = reader.GetString(0);
                    string name = reader.GetString(1);
                    string area = reader.IsDBNull(2) ? source.Division : reader.GetString(2);
                    object wc = reader.IsDBNull(3) ? DBNull.Value : reader.GetString(3);
                    object st = reader.IsDBNull(4) ? DBNull.Value : reader.GetString(4);
                    dt.Rows.Add(code, name, area, wc, st);
                }
            }

            if (dt.Rows.Count == 0) return 0;

            using (var destConn = new SqlConnection(_destConnStr))
            {
                await destConn.OpenAsync(cancellationToken);
                const string createTemp = @"
CREATE TABLE #Stage_MasterMachines (
    [MachCode]     NVARCHAR(100) NOT NULL,
    [MachName]     NVARCHAR(300) NOT NULL,
    [Area]         NVARCHAR(100) NULL,
    [WorkCellCode] NVARCHAR(100) NULL,
    [MachStatus]   NVARCHAR(20)  NULL
);";
                using (var cmdTemp = new SqlCommand(createTemp, destConn))
                {
                    await cmdTemp.ExecuteNonQueryAsync(cancellationToken);
                }

                using (var bcp = new SqlBulkCopy(destConn))
                {
                    bcp.DestinationTableName = "#Stage_MasterMachines";
                    bcp.ColumnMappings.Add("MachCode", "MachCode");
                    bcp.ColumnMappings.Add("MachName", "MachName");
                    bcp.ColumnMappings.Add("Area", "Area");
                    bcp.ColumnMappings.Add("WorkCellCode", "WorkCellCode");
                    bcp.ColumnMappings.Add("MachStatus", "MachStatus");
                    await bcp.WriteToServerAsync(dt, cancellationToken);
                }

                const string mergeSql = @"
IF EXISTS (SELECT * FROM sys.tables WHERE name = 'MasterMachines' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    ;WITH DedupMach AS (
        SELECT MachCode, MachName, Area, WorkCellCode, MachStatus,
               ROW_NUMBER() OVER (PARTITION BY MachCode ORDER BY CASE WHEN WorkCellCode IS NOT NULL THEN 0 ELSE 1 END) AS rn
        FROM #Stage_MasterMachines
    )
    MERGE INTO [dbo].[MasterMachines] AS target
    USING (SELECT * FROM DedupMach WHERE rn = 1) AS src
    ON target.MachCode = src.MachCode
    WHEN MATCHED THEN
        UPDATE SET
            target.MachName = COALESCE(NULLIF(src.MachName, ''), target.MachName),
            target.Area = COALESCE(NULLIF(src.Area, ''), target.Area),
            target.WorkCellCode = COALESCE(NULLIF(src.WorkCellCode, ''), target.WorkCellCode),
            target.MachStatus = COALESCE(NULLIF(src.MachStatus, ''), target.MachStatus)
    WHEN NOT MATCHED THEN
        INSERT (MachCode, MachName, Area, WorkCellCode, MachStatus)
        VALUES (src.MachCode, src.MachName, src.Area, src.WorkCellCode, src.MachStatus);
END;

DROP TABLE #Stage_MasterMachines;";
                using var cmdMerge = new SqlCommand(mergeSql, destConn);
                cmdMerge.CommandTimeout = 180;
                await cmdMerge.ExecuteNonQueryAsync(cancellationToken);
                return dt.Rows.Count;
            }
        }
        catch (Exception ex)
        {
            _logger($"⚠️ Warning syncing MasterMachines for {source.Division}: {ex.Message}");
            return 0;
        }
    }

    private async Task<DataTable> ExtractMachinesProcessDataAsync(
        SyncSourceConfig source,
        CancellationToken cancellationToken)
    {
        var dt = new DataTable();
        dt.Columns.Add("MachCode", typeof(string));
        dt.Columns.Add("ProcCode", typeof(string));
        dt.Columns.Add("WorkCellCode", typeof(string));
        dt.Columns.Add("CurrentCount", typeof(int));
        dt.Columns.Add("MaxCount", typeof(int));
        dt.Columns.Add("Division", typeof(string));

        using var conn = new SqlConnection(source.ConnectionString);
        await conn.OpenAsync(cancellationToken);

        var mpCols = await SourceSchemaHelper.GetTableColumnsAsync(conn, "dmMachinesProcess", cancellationToken);
        if (!mpCols.Contains("MachCode") || !mpCols.Contains("ProcCode")) return dt;
        var mCols = await SourceSchemaHelper.GetTableColumnsAsync(conn, "dmMachines", cancellationToken);

        string wcExpr = mCols.Contains("MachWorkCellCode")
            ? "LTRIM(RTRIM(ISNULL(m.MachWorkCellCode, '')))"
            : "''";
        string curCntExpr = mpCols.Contains("CurrentCount") ? "ISNULL(mp.CurrentCount, 0)" : "CAST(0 AS INT)";
        string maxCntExpr = mpCols.Contains("MaxCount") ? "ISNULL(mp.MaxCount, 0)" : "CAST(0 AS INT)";

        string sql = $@"
SELECT
    LTRIM(RTRIM(ISNULL(mp.MachCode, ''))) AS [MachCode],
    LTRIM(RTRIM(ISNULL(mp.ProcCode, ''))) AS [ProcCode],
    {wcExpr} AS [WorkCellCode],
    {curCntExpr} AS [CurrentCount],
    {maxCntExpr} AS [MaxCount]
FROM dmMachinesProcess mp WITH (NOLOCK)
LEFT JOIN dmMachines m WITH (NOLOCK) ON mp.MachCode = m.MachCode
WHERE mp.MachCode IS NOT NULL
  AND LTRIM(RTRIM(mp.MachCode)) <> ''
  AND mp.ProcCode IS NOT NULL
  AND LTRIM(RTRIM(mp.ProcCode)) <> '';";

        using var cmd = new SqlCommand(sql, conn);
        cmd.CommandTimeout = 300;

        using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            string machCode = reader.GetString(0);
            string procCode = reader.GetString(1);
            string workCellCode = reader.IsDBNull(2) ? "" : reader.GetString(2);
            int currentCount = reader.IsDBNull(3) ? 0 : Convert.ToInt32(reader.GetValue(3));
            int maxCount = reader.IsDBNull(4) ? 0 : Convert.ToInt32(reader.GetValue(4));

            dt.Rows.Add(machCode, procCode, workCellCode, currentCount, maxCount, source.Division);
        }

        return dt;
    }

    private async Task<int> UpsertToDestinationAsync(
        string division,
        DataTable dt,
        CancellationToken cancellationToken)
    {
        if (dt.Rows.Count == 0) return 0;

        using var conn = new SqlConnection(_destConnStr);
        await conn.OpenAsync(cancellationToken);

        const string createTempSql = @"
CREATE TABLE #Stage_MachinesProcess (
    [MachCode]     NVARCHAR(50) NOT NULL,
    [ProcCode]     NVARCHAR(50) NOT NULL,
    [WorkCellCode] NVARCHAR(50) NULL,
    [CurrentCount] INT          NULL,
    [MaxCount]     INT          NULL,
    [Division]     NVARCHAR(50) NULL
);";

        using (var cmdTemp = new SqlCommand(createTempSql, conn))
        {
            await cmdTemp.ExecuteNonQueryAsync(cancellationToken);
        }

        using (var bcp = new SqlBulkCopy(conn, SqlBulkCopyOptions.Default, null))
        {
            bcp.DestinationTableName = "#Stage_MachinesProcess";
            bcp.BulkCopyTimeout = 300;
            bcp.BatchSize = 5000;

            bcp.ColumnMappings.Add("MachCode", "MachCode");
            bcp.ColumnMappings.Add("ProcCode", "ProcCode");
            bcp.ColumnMappings.Add("WorkCellCode", "WorkCellCode");
            bcp.ColumnMappings.Add("CurrentCount", "CurrentCount");
            bcp.ColumnMappings.Add("MaxCount", "MaxCount");
            bcp.ColumnMappings.Add("Division", "Division");

            await bcp.WriteToServerAsync(dt, cancellationToken);
        }

        const string mergeSql = @"
MERGE INTO [dbo].[CI_MachinesProcess] AS target
USING (
    SELECT
        MachCode, ProcCode, WorkCellCode, CurrentCount, MaxCount, Division,
        ROW_NUMBER() OVER (PARTITION BY MachCode, ProcCode ORDER BY CurrentCount DESC) AS rn
    FROM #Stage_MachinesProcess
) AS src
ON (
    target.MachCode = src.MachCode
    AND target.ProcCode = src.ProcCode
    AND src.rn = 1
)
WHEN MATCHED THEN
    UPDATE SET
        target.WorkCellCode = src.WorkCellCode,
        target.CurrentCount = src.CurrentCount,
        target.MaxCount = src.MaxCount,
        target.Division = src.Division,
        target.LastSyncDate = GETDATE()
WHEN NOT MATCHED BY TARGET AND src.rn = 1 THEN
    INSERT (MachCode, ProcCode, WorkCellCode, CurrentCount, MaxCount, Division, LastSyncDate)
    VALUES (src.MachCode, src.ProcCode, src.WorkCellCode, src.CurrentCount, src.MaxCount, src.Division, GETDATE())
WHEN NOT MATCHED BY SOURCE AND target.Division = @Division THEN
    DELETE;

IF EXISTS (SELECT * FROM sys.tables WHERE name = 'MasterMachines' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    UPDATE m
    SET m.WorkCellCode = s.WorkCellCode
    FROM [dbo].[MasterMachines] m
    INNER JOIN (
        SELECT DISTINCT MachCode, WorkCellCode
        FROM #Stage_MachinesProcess
        WHERE WorkCellCode IS NOT NULL AND LTRIM(RTRIM(WorkCellCode)) <> ''
    ) s ON m.MachCode = s.MachCode;
END;

DROP TABLE #Stage_MachinesProcess;
";

        using (var cmdMerge = new SqlCommand(mergeSql, conn))
        {
            cmdMerge.CommandTimeout = 300;
            cmdMerge.Parameters.AddWithValue("@Division", division);
            int affected = await cmdMerge.ExecuteNonQueryAsync(cancellationToken);
            return dt.Rows.Count;
        }
    }
}
