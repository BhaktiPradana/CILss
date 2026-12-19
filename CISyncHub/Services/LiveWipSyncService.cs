using System;
using System.Data;
using System.Data.SqlClient;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using CISyncHub.Models;

namespace CISyncHub.Services;

public class LiveWipSyncService
{
    private readonly string _destConnStr;
    private readonly Action<string> _logger;

    public LiveWipSyncService(string destConnStr, Action<string> logger)
    {
        _destConnStr = destConnStr;
        _logger = logger;
    }

    public async Task EnsureDestinationTableExistsAsync(CancellationToken cancellationToken = default)
    {
        _logger("Checking destination table [dbo].[CI_LiveWIP] in CI_LSS...");
        const string ddl = @"
IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'CI_LiveWIP' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE [dbo].[CI_LiveWIP] (
        [Division]           NVARCHAR(50)  NOT NULL,
        [DeviceCode]         NVARCHAR(100) NOT NULL,
        [PONumber]           NVARCHAR(50)  NOT NULL,
        [SerialPaperNo]      NVARCHAR(50)  NOT NULL,
        [WipQty]             FLOAT         NOT NULL DEFAULT (0),
        [InitialQty]         FLOAT         NOT NULL DEFAULT (0),
        [TransStatus]        NVARCHAR(10)  NOT NULL,
        [WipCategory]        NVARCHAR(20)  NOT NULL,
        [CurrentProcess]     NVARCHAR(50)  NULL,
        [NextProcess]        NVARCHAR(50)  NULL,
        [EffectiveProcess]   NVARCHAR(50)  NOT NULL,
        [EffectiveProcName]  NVARCHAR(150) NULL,
        [EffectiveProcSeq]   INT           NOT NULL DEFAULT (0),
        [Area]               NVARCHAR(100) NULL,
        [CurrentProcessDate] DATETIME      NULL,
        [StartDate]          DATE          NULL,
        [HoldRemark]         NVARCHAR(250) NULL,
        [HoldEng]            NVARCHAR(100) NULL,
        [HoldDate]           DATETIME      NULL,
        [SourceServer]       NVARCHAR(100) NULL,
        [SourceDatabase]     NVARCHAR(100) NULL,
        [LastSyncDate]       DATETIME      NOT NULL DEFAULT (GETDATE()),
        CONSTRAINT [PK_CI_LiveWIP] PRIMARY KEY CLUSTERED (
            [Division] ASC,
            [DeviceCode] ASC,
            [PONumber] ASC,
            [SerialPaperNo] ASC
        )
    );
END;

IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'IX_CI_LiveWIP_Division_EffectiveProc' AND object_id = OBJECT_ID('dbo.CI_LiveWIP'))
BEGIN
    CREATE NONCLUSTERED INDEX [IX_CI_LiveWIP_Division_EffectiveProc]
        ON [dbo].[CI_LiveWIP] ([Division] ASC, [EffectiveProcess] ASC, [WipCategory] ASC)
        INCLUDE ([WipQty], [EffectiveProcSeq], [CurrentProcessDate]);
END;

IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'IX_CI_LiveWIP_PONumber' AND object_id = OBJECT_ID('dbo.CI_LiveWIP'))
BEGIN
    CREATE NONCLUSTERED INDEX [IX_CI_LiveWIP_PONumber]
        ON [dbo].[CI_LiveWIP] ([PONumber] ASC);
END;

IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'IX_CI_LiveWIP_DeviceCode' AND object_id = OBJECT_ID('dbo.CI_LiveWIP'))
BEGIN
    CREATE NONCLUSTERED INDEX [IX_CI_LiveWIP_DeviceCode]
        ON [dbo].[CI_LiveWIP] ([DeviceCode] ASC);
END;

IF EXISTS (SELECT * FROM sys.tables WHERE name = 'MasterMachines' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    IF NOT EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID('dbo.MasterMachines') AND name = 'MachStatus')
        ALTER TABLE [dbo].[MasterMachines] ADD [MachStatus] NVARCHAR(20) NULL;
END;";

        using var conn = new SqlConnection(_destConnStr);
        await conn.OpenAsync(cancellationToken);
        using var cmd = new SqlCommand(ddl, conn);
        cmd.CommandTimeout = 120;
        await cmd.ExecuteNonQueryAsync(cancellationToken);
        _logger("✅ Table [dbo].[CI_LiveWIP] schema is verified and ready.");
    }

    public async Task<SyncResult> SyncSourceAsync(SyncSourceConfig source, CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var result = new SyncResult { TaskName = "Live WIP Sync", Division = source.Division };

        _logger("------------------------------------------------------------");
        _logger($"[START] Syncing Live WIP (dmPChartDetail): {source.Division} ({source.Name})...");
        _logger($"Source: {source.ServerName} -> DB: {source.DatabaseName}");

        try
        {
            var dt = await ExtractLiveWipAsync(source, cancellationToken);
            result.RecordsExtracted = dt.Rows.Count;
            _logger($"Extracted {result.RecordsExtracted:N0} active WIP lots (TRIN/TROT/HOLD) from {source.Division}.");

            result.RecordsUpserted = await ReplaceDivisionWipInDestinationAsync(source.Division, dt, cancellationToken);
            _logger($"✅ Replaced/Updated {result.RecordsUpserted:N0} active WIP lots in [dbo].[CI_LiveWIP] for {source.Division}.");

            int machUpdated = await SyncLiveMachineStatusAsync(source, cancellationToken);
            if (machUpdated > 0)
            {
                _logger($"✅ Updated live MachStatus (INPR/IDLE/BYOF/DOWN) for {machUpdated:N0} machines ({source.Division}).");
            }

            var alertSvc = new WipAlertHistoryService(_destConnStr, _logger);
            await alertSvc.EvaluateAndLogBreachesAsync(source.Division, cancellationToken);

            result.Success = true;
        }
        catch (Exception ex)
        {
            result.Success = false;
            result.ErrorMessage = ex.Message;
            _logger($"❌ Error syncing Live WIP for {source.Division}: {ex.Message}");
        }
        finally
        {
            sw.Stop();
            result.Duration = sw.Elapsed;
            _logger($"[END] Live WIP {source.Division} finished in {sw.Elapsed.TotalSeconds:F2}s.");
        }

        return result;
    }

    // Extract active TRIN/TROT/HOLD lots (excluding finished FNSH/FG lots)
    private async Task<DataTable> ExtractLiveWipAsync(SyncSourceConfig source, CancellationToken cancellationToken)
    {
        var dt = new DataTable();
        dt.Columns.Add("Division", typeof(string));
        dt.Columns.Add("DeviceCode", typeof(string));
        dt.Columns.Add("PONumber", typeof(string));
        dt.Columns.Add("SerialPaperNo", typeof(string));
        dt.Columns.Add("WipQty", typeof(double));
        dt.Columns.Add("InitialQty", typeof(double));
        dt.Columns.Add("TransStatus", typeof(string));
        dt.Columns.Add("WipCategory", typeof(string));
        dt.Columns.Add("CurrentProcess", typeof(string));
        dt.Columns.Add("NextProcess", typeof(string));
        dt.Columns.Add("EffectiveProcess", typeof(string));
        dt.Columns.Add("EffectiveProcName", typeof(string));
        dt.Columns.Add("EffectiveProcSeq", typeof(int));
        dt.Columns.Add("Area", typeof(string));
        dt.Columns.Add("CurrentProcessDate", typeof(DateTime));
        dt.Columns.Add("StartDate", typeof(DateTime));
        dt.Columns.Add("HoldRemark", typeof(string));
        dt.Columns.Add("HoldEng", typeof(string));
        dt.Columns.Add("HoldDate", typeof(DateTime));
        dt.Columns.Add("SourceServer", typeof(string));
        dt.Columns.Add("SourceDatabase", typeof(string));

        using var conn = new SqlConnection(source.ConnectionString);
        await conn.OpenAsync(cancellationToken);

        var procCols = await SourceSchemaHelper.GetTableColumnsAsync(conn, "dmProcess", cancellationToken);
        var pchartCols = await SourceSchemaHelper.GetTableColumnsAsync(conn, "dmPChartDetail", cancellationToken);
        var dpCols = await SourceSchemaHelper.GetTableColumnsAsync(conn, "dmDeviceProcess", cancellationToken);

        string areaColExpr = SourceSchemaHelper.CoalesceStringCols(procCols, "prEff", "PROD", "Area", "ProcAreaCode");
        string opticPackFilter = pchartCols.Contains("PackingStatus") ? "AND ISNULL(d.PackingStatus, 0) = 0" : "";
        string endOfProcFilter = dpCols.Contains("EndOfProcess") ? "AND ISNULL(dpCurr.EndOfProcess, 0) = 0" : "";

        string sql = $@"
;WITH ActiveLots AS (
    SELECT
        LTRIM(RTRIM(ISNULL(d.DeviceCode, h.DeviceCode))) AS DeviceCode,
        LTRIM(RTRIM(d.PONumber)) AS PONumber,
        LTRIM(RTRIM(d.SerialPaperNo)) AS SerialPaperNo,
        CASE
            WHEN ISNULL(d.QtyOut, 0) > 0 THEN CAST(d.QtyOut AS FLOAT)
            ELSE CAST(ISNULL(d.Qty, 0) - ISNULL(d.ScrapQty, 0) AS FLOAT)
        END AS WipQty,
        CAST(ISNULL(d.Qty, 0) AS FLOAT) AS InitialQty,
        UPPER(LTRIM(RTRIM(ISNULL(d.TransStatus, '')))) AS TransStatus,
        LTRIM(RTRIM(ISNULL(d.CurrentProcess, ''))) AS CurrentProcess,
        LTRIM(RTRIM(ISNULL(d.NextProcess, ''))) AS NextProcess,
        CASE
            WHEN UPPER(LTRIM(RTRIM(ISNULL(d.TransStatus, '')))) = 'TROT' THEN LTRIM(RTRIM(ISNULL(d.NextProcess, '')))
            ELSE LTRIM(RTRIM(ISNULL(d.CurrentProcess, '')))
        END AS EffectiveProcess,
        CASE
            WHEN UPPER(LTRIM(RTRIM(ISNULL(d.TransStatus, '')))) = 'TRIN' THEN 'IN_PROCESS'
            WHEN UPPER(LTRIM(RTRIM(ISNULL(d.TransStatus, '')))) = 'TROT' THEN 'QUEUE'
            ELSE 'HOLD'
        END AS WipCategory,
        d.CurrentProcessDate,
        d.StartDate
    FROM dmPChartDetail d WITH (NOLOCK)
    LEFT JOIN dmPChartHeader h WITH (NOLOCK) ON d.PONumber = h.PONumber
    LEFT JOIN dmDeviceProcess dpCurr WITH (NOLOCK)
        ON LTRIM(RTRIM(ISNULL(d.DeviceCode, h.DeviceCode))) = dpCurr.DeviceCode
        AND LTRIM(RTRIM(ISNULL(d.CurrentProcess, ''))) = dpCurr.ProcCode
    WHERE d.FinishDate IS NULL
      AND ISNULL(d.SAPConfirmStatus, 0) = 0
      AND (h.ActualFinishDate IS NULL)
      AND (d.ScrapStatus IS NULL OR LTRIM(RTRIM(d.ScrapStatus)) = '' OR UPPER(LTRIM(RTRIM(d.ScrapStatus))) IN ('NO', 'N', 'NONE'))
      AND UPPER(LTRIM(RTRIM(ISNULL(d.TransStatus, '')))) IN ('TRIN', 'TROT', 'HOLD')
      {opticPackFilter}
      AND (
          UPPER(LTRIM(RTRIM(ISNULL(d.TransStatus, '')))) <> 'TROT'
          OR (
              LTRIM(RTRIM(ISNULL(d.NextProcess, ''))) <> ''
              AND UPPER(LTRIM(RTRIM(ISNULL(d.NextProcess, '')))) NOT IN ('FNSH', 'FINISH', 'FG')
              {endOfProcFilter}
          )
      )
)
SELECT
    a.DeviceCode,
    a.PONumber,
    a.SerialPaperNo,
    a.WipQty,
    a.InitialQty,
    a.TransStatus,
    a.WipCategory,
    a.CurrentProcess,
    a.NextProcess,
    a.EffectiveProcess,
    COALESCE(NULLIF(LTRIM(RTRIM(prEff.ProcName)), ''), a.EffectiveProcess) AS EffectiveProcName,
    COALESCE(dpEff.Seq, prEff.ProcSeq, 999) AS EffectiveProcSeq,
    {areaColExpr} AS Area,
    a.CurrentProcessDate,
    a.StartDate,
    ISNULL(ht.HoldRemark, '') AS HoldRemark,
    ISNULL(ht.HoldEng, '') AS HoldEng,
    ht.HoldDate
FROM ActiveLots a
LEFT JOIN dmProcess prEff WITH (NOLOCK) ON a.EffectiveProcess = prEff.ProcCode
LEFT JOIN dmDeviceProcess dpEff WITH (NOLOCK) ON a.DeviceCode = dpEff.DeviceCode AND a.EffectiveProcess = dpEff.ProcCode
OUTER APPLY (
    SELECT TOP 1 HoldRemark, HoldEng, HoldDate
    FROM dmHoldTransaction ht0 WITH (NOLOCK)
    WHERE ht0.SerialPaperNo = a.SerialPaperNo
      AND ht0.UnHoldDate IS NULL
    ORDER BY ht0.HoldDate DESC
) ht
WHERE a.WipQty > 0
  AND a.DeviceCode <> ''
  AND a.PONumber <> ''
  AND a.SerialPaperNo <> ''
  AND a.EffectiveProcess <> ''
  AND UPPER(a.EffectiveProcess) NOT IN ('FNSH', 'FINISH', 'FG');";

        using var cmd = new SqlCommand(sql, conn);
        cmd.CommandTimeout = 300;

        using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            string devCode = reader.IsDBNull(0) ? "" : reader.GetString(0).Trim();
            string poNum = reader.IsDBNull(1) ? "" : reader.GetString(1).Trim();
            string spNo = reader.IsDBNull(2) ? "" : reader.GetString(2).Trim();
            double wipQty = reader.IsDBNull(3) ? 0 : Convert.ToDouble(reader.GetValue(3));
            double initQty = reader.IsDBNull(4) ? 0 : Convert.ToDouble(reader.GetValue(4));
            string status = reader.IsDBNull(5) ? "TRIN" : reader.GetString(5).Trim();
            string category = reader.IsDBNull(6) ? "IN_PROCESS" : reader.GetString(6).Trim();
            string currProc = reader.IsDBNull(7) ? "" : reader.GetString(7).Trim();
            string nextProc = reader.IsDBNull(8) ? "" : reader.GetString(8).Trim();
            string effProc = reader.IsDBNull(9) ? "" : reader.GetString(9).Trim();
            string effProcName = reader.IsDBNull(10) ? effProc : reader.GetString(10).Trim();
            int effSeq = reader.IsDBNull(11) ? 999 : Convert.ToInt32(reader.GetValue(11));
            string area = reader.IsDBNull(12) ? "PROD" : reader.GetString(12).Trim();
            object currProcDate = reader.IsDBNull(13) ? DBNull.Value : reader.GetDateTime(13);
            object startDate = reader.IsDBNull(14) ? DBNull.Value : reader.GetDateTime(14).Date;
            string holdRemark = reader.IsDBNull(15) ? "" : reader.GetString(15).Trim();
            string holdEng = reader.IsDBNull(16) ? "" : reader.GetString(16).Trim();
            object holdDate = reader.IsDBNull(17) ? DBNull.Value : reader.GetDateTime(17);

            dt.Rows.Add(
                source.Division,
                devCode,
                poNum,
                spNo,
                wipQty,
                initQty,
                status,
                category,
                currProc,
                nextProc,
                effProc,
                effProcName,
                effSeq,
                area,
                currProcDate,
                startDate,
                holdRemark,
                holdEng,
                holdDate,
                source.ServerName,
                source.DatabaseName);
        }

        return dt;
    }

    // Transactional replace-by-division snapshot in CI_LiveWIP
    private async Task<int> ReplaceDivisionWipInDestinationAsync(
        string division,
        DataTable dt,
        CancellationToken cancellationToken)
    {
        using var conn = new SqlConnection(_destConnStr);
        await conn.OpenAsync(cancellationToken);

        const string createStageSql = @"
CREATE TABLE #Stage_LiveWIP (
    [Division]           NVARCHAR(50)  NOT NULL,
    [DeviceCode]         NVARCHAR(100) NOT NULL,
    [PONumber]           NVARCHAR(50)  NOT NULL,
    [SerialPaperNo]      NVARCHAR(50)  NOT NULL,
    [WipQty]             FLOAT         NOT NULL,
    [InitialQty]         FLOAT         NOT NULL,
    [TransStatus]        NVARCHAR(10)  NOT NULL,
    [WipCategory]        NVARCHAR(20)  NOT NULL,
    [CurrentProcess]     NVARCHAR(50)  NULL,
    [NextProcess]        NVARCHAR(50)  NULL,
    [EffectiveProcess]   NVARCHAR(50)  NOT NULL,
    [EffectiveProcName]  NVARCHAR(150) NULL,
    [EffectiveProcSeq]   INT           NOT NULL,
    [Area]               NVARCHAR(100) NULL,
    [CurrentProcessDate] DATETIME      NULL,
    [StartDate]          DATE          NULL,
    [HoldRemark]         NVARCHAR(250) NULL,
    [HoldEng]            NVARCHAR(100) NULL,
    [HoldDate]           DATETIME      NULL,
    [SourceServer]       NVARCHAR(100) NULL,
    [SourceDatabase]     NVARCHAR(100) NULL
);";

        using (var cmdStage = new SqlCommand(createStageSql, conn))
        {
            await cmdStage.ExecuteNonQueryAsync(cancellationToken);
        }

        if (dt.Rows.Count > 0)
        {
            using var bcp = new SqlBulkCopy(conn, SqlBulkCopyOptions.Default, null);
            bcp.DestinationTableName = "#Stage_LiveWIP";
            bcp.BulkCopyTimeout = 300;
            bcp.BatchSize = 5000;

            foreach (DataColumn col in dt.Columns)
            {
                bcp.ColumnMappings.Add(col.ColumnName, col.ColumnName);
            }

            await bcp.WriteToServerAsync(dt, cancellationToken);
        }

        const string mergeSql = @"
BEGIN TRANSACTION;
BEGIN TRY
    ;WITH DedupStage AS (
        SELECT *,
               ROW_NUMBER() OVER (
                   PARTITION BY Division, DeviceCode, PONumber, SerialPaperNo
                   ORDER BY CurrentProcessDate DESC
               ) AS rn
        FROM #Stage_LiveWIP
    )
    MERGE INTO [dbo].[CI_LiveWIP] AS target
    USING (SELECT * FROM DedupStage WHERE rn = 1) AS src
    ON (
        target.Division = src.Division
        AND target.DeviceCode = src.DeviceCode
        AND target.PONumber = src.PONumber
        AND target.SerialPaperNo = src.SerialPaperNo
    )
    WHEN MATCHED THEN
        UPDATE SET
            target.WipQty             = src.WipQty,
            target.InitialQty         = src.InitialQty,
            target.TransStatus        = src.TransStatus,
            target.WipCategory        = src.WipCategory,
            target.CurrentProcess     = src.CurrentProcess,
            target.NextProcess        = src.NextProcess,
            target.EffectiveProcess   = src.EffectiveProcess,
            target.EffectiveProcName  = src.EffectiveProcName,
            target.EffectiveProcSeq   = src.EffectiveProcSeq,
            target.Area               = src.Area,
            target.CurrentProcessDate = src.CurrentProcessDate,
            target.StartDate          = src.StartDate,
            target.HoldRemark         = src.HoldRemark,
            target.HoldEng            = src.HoldEng,
            target.HoldDate           = src.HoldDate,
            target.SourceServer       = src.SourceServer,
            target.SourceDatabase     = src.SourceDatabase,
            target.LastSyncDate       = GETDATE()
    WHEN NOT MATCHED BY TARGET THEN
        INSERT (
            Division, DeviceCode, PONumber, SerialPaperNo, WipQty, InitialQty,
            TransStatus, WipCategory, CurrentProcess, NextProcess, EffectiveProcess,
            EffectiveProcName, EffectiveProcSeq, Area, CurrentProcessDate, StartDate,
            HoldRemark, HoldEng, HoldDate, SourceServer, SourceDatabase, LastSyncDate
        )
        VALUES (
            src.Division, src.DeviceCode, src.PONumber, src.SerialPaperNo, src.WipQty, src.InitialQty,
            src.TransStatus, src.WipCategory, src.CurrentProcess, src.NextProcess, src.EffectiveProcess,
            src.EffectiveProcName, src.EffectiveProcSeq, src.Area, src.CurrentProcessDate, src.StartDate,
            src.HoldRemark, src.HoldEng, src.HoldDate, src.SourceServer, src.SourceDatabase, GETDATE()
        );

    DELETE target
    FROM [dbo].[CI_LiveWIP] target
    WHERE target.Division = @Division
      AND NOT EXISTS (
          SELECT 1 FROM #Stage_LiveWIP s
          WHERE s.Division = target.Division
            AND s.DeviceCode = target.DeviceCode
            AND s.PONumber = target.PONumber
            AND s.SerialPaperNo = target.SerialPaperNo
      );

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;

DROP TABLE #Stage_LiveWIP;";

        using var cmdMerge = new SqlCommand(mergeSql, conn);
        cmdMerge.CommandTimeout = 300;
        cmdMerge.Parameters.AddWithValue("@Division", division);
        await cmdMerge.ExecuteNonQueryAsync(cancellationToken);

        return dt.Rows.Count;
    }

    // Refresh live machine health (INPR/IDLE/BYOF/DOWN) in MasterMachines
    private async Task<int> SyncLiveMachineStatusAsync(SyncSourceConfig source, CancellationToken cancellationToken)
    {
        try
        {
            var dt = new DataTable();
            dt.Columns.Add("MachCode", typeof(string));
            dt.Columns.Add("MachStatus", typeof(string));

            const string srcSql = @"
IF OBJECT_ID('dmMachines', 'U') IS NOT NULL
BEGIN
    SELECT
        LTRIM(RTRIM(MachCode)) AS MachCode,
        UPPER(LTRIM(RTRIM(ISNULL(MachStatus, 'IDLE')))) AS MachStatus
    FROM dmMachines WITH (NOLOCK)
    WHERE MachCode IS NOT NULL AND LTRIM(RTRIM(MachCode)) <> '';
END";

            using (var srcConn = new SqlConnection(source.ConnectionString))
            {
                await srcConn.OpenAsync(cancellationToken);
                using var cmd = new SqlCommand(srcSql, srcConn) { CommandTimeout = 120 };
                using var rdr = await cmd.ExecuteReaderAsync(cancellationToken);
                while (await rdr.ReadAsync(cancellationToken))
                {
                    dt.Rows.Add(rdr.GetString(0), rdr.IsDBNull(1) ? "IDLE" : rdr.GetString(1));
                }
            }

            if (dt.Rows.Count == 0) return 0;

            using var destConn = new SqlConnection(_destConnStr);
            await destConn.OpenAsync(cancellationToken);

            const string stageSql = @"
CREATE TABLE #Stage_MachStatus (
    [MachCode]   NVARCHAR(100) NOT NULL,
    [MachStatus] NVARCHAR(20)  NULL
);";
            using (var cmdCreate = new SqlCommand(stageSql, destConn))
            {
                await cmdCreate.ExecuteNonQueryAsync(cancellationToken);
            }

            using (var bcp = new SqlBulkCopy(destConn))
            {
                bcp.DestinationTableName = "#Stage_MachStatus";
                bcp.ColumnMappings.Add("MachCode", "MachCode");
                bcp.ColumnMappings.Add("MachStatus", "MachStatus");
                await bcp.WriteToServerAsync(dt, cancellationToken);
            }

            const string updateSql = @"
IF EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID('dbo.MasterMachines') AND name = 'MachStatus')
BEGIN
    UPDATE m
    SET m.MachStatus = s.MachStatus
    FROM [dbo].[MasterMachines] m
    INNER JOIN #Stage_MachStatus s ON LTRIM(RTRIM(m.MachCode)) = s.MachCode;
END;
DROP TABLE #Stage_MachStatus;";

            using var cmdUpd = new SqlCommand(updateSql, destConn) { CommandTimeout = 120 };
            await cmdUpd.ExecuteNonQueryAsync(cancellationToken);
            return dt.Rows.Count;
        }
        catch (Exception ex)
        {
            _logger($"⚠️ Warning updating live MachStatus for {source.Division}: {ex.Message}");
            return 0;
        }
    }
}
