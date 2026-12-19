using System;
using System.Data.SqlClient;
using System.Threading;
using System.Threading.Tasks;

namespace CISyncHub.Services;

// Evaluates Actual WIP (CI_LiveWIP) vs WipMax (CI_WeeklyDemand) and appends hourly breach history to CI_WipAlertHistory
public class WipAlertHistoryService
{
    private readonly string _destConnStr;
    private readonly Action<string> _logger;

    public WipAlertHistoryService(string destConnStr, Action<string> logger)
    {
        _destConnStr = destConnStr;
        _logger = logger;
    }

    public async Task EnsureDestinationTableExistsAsync(CancellationToken cancellationToken = default)
    {
        const string ddl = @"
IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = 'CI_WipAlertHistory' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE [dbo].[CI_WipAlertHistory] (
        [AlertDate]       DATE           NOT NULL,
        [AlertHour]       TINYINT        NOT NULL,
        [Division]        NVARCHAR(50)   NOT NULL,
        [DeviceCode]      NVARCHAR(100)  NOT NULL,
        [ProcCode]        NVARCHAR(50)   NOT NULL,
        [ProcName]        NVARCHAR(150)  NULL,
        [Area]            NVARCHAR(100)  NULL,
        [WeekCode]        INT            NOT NULL,
        [DemandPerWeek]   DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [DemandPerDay]    DECIMAL(18, 4) NOT NULL DEFAULT (0),
        [WipMin]          DECIMAL(18, 4) NOT NULL DEFAULT (0),
        [WipMax]          DECIMAL(18, 4) NOT NULL DEFAULT (0),
        [ActualWipQty]    DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [QueueWipQty]     DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [InProcessWipQty] DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [HoldWipQty]      DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [ExcessWipQty]    DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [ExcessPercent]   DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [LotCount]        INT            NOT NULL DEFAULT (0),
        [AlertSeverity]   NVARCHAR(20)   NOT NULL DEFAULT ('OVER_MAX'),
        [RecordedAt]      DATETIME       NOT NULL DEFAULT (GETDATE()),
        CONSTRAINT [PK_CI_WipAlertHistory] PRIMARY KEY CLUSTERED (
            [AlertDate] DESC,
            [AlertHour] DESC,
            [Division] ASC,
            [DeviceCode] ASC,
            [ProcCode] ASC
        )
    );
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_CI_WipAlertHistory_Device_Proc' AND object_id = OBJECT_ID('dbo.CI_WipAlertHistory'))
BEGIN
    CREATE NONCLUSTERED INDEX [IX_CI_WipAlertHistory_Device_Proc]
        ON [dbo].[CI_WipAlertHistory] ([DeviceCode] ASC, [ProcCode] ASC, [AlertDate] DESC);
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_CI_WipAlertHistory_RecordedAt' AND object_id = OBJECT_ID('dbo.CI_WipAlertHistory'))
BEGIN
    CREATE NONCLUSTERED INDEX [IX_CI_WipAlertHistory_RecordedAt]
        ON [dbo].[CI_WipAlertHistory] ([RecordedAt] DESC);
END;";

        using var conn = new SqlConnection(_destConnStr);
        await conn.OpenAsync(cancellationToken);
        using var cmd = new SqlCommand(ddl, conn) { CommandTimeout = 120 };
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<int> EvaluateAndLogBreachesAsync(string? division = null, CancellationToken cancellationToken = default)
    {
        try
        {
            await EnsureDestinationTableExistsAsync(cancellationToken);

            const string sql = @"
IF OBJECT_ID('dbo.CI_LiveWIP', 'U') IS NULL OR OBJECT_ID('dbo.CI_WeeklyDemand', 'U') IS NULL
    RETURN;

IF COL_LENGTH('dbo.CI_WeeklyDemand', 'WipMax') IS NULL
    RETURN;

DECLARE @Now DATETIME = GETDATE();
DECLARE @AlertDate DATE = CAST(@Now AS DATE);
DECLARE @AlertHour TINYINT = CAST(DATEPART(HOUR, @Now) AS TINYINT);
DECLARE @CurrentWeekCode INT = YEAR(@Now) * 100 + DATEPART(ISO_WEEK, @Now);

;WITH ActualAgg AS (
    SELECT
        LTRIM(RTRIM(w.Division)) AS Division,
        LTRIM(RTRIM(w.DeviceCode)) AS DeviceCode,
        LTRIM(RTRIM(w.EffectiveProcess)) AS ProcCode,
        MAX(COALESCE(NULLIF(LTRIM(RTRIM(w.EffectiveProcName)), ''), LTRIM(RTRIM(w.EffectiveProcess)))) AS ProcName,
        MAX(COALESCE(NULLIF(LTRIM(RTRIM(w.Area)), ''), 'PROD')) AS Area,
        CAST(SUM(w.WipQty) AS DECIMAL(18, 2)) AS ActualWipQty,
        CAST(SUM(CASE WHEN w.WipCategory = 'QUEUE' OR w.TransStatus = 'TROT' THEN w.WipQty ELSE 0 END) AS DECIMAL(18, 2)) AS QueueWipQty,
        CAST(SUM(CASE WHEN w.WipCategory = 'IN_PROCESS' OR w.TransStatus = 'TRIN' THEN w.WipQty ELSE 0 END) AS DECIMAL(18, 2)) AS InProcessWipQty,
        CAST(SUM(CASE WHEN w.WipCategory = 'HOLD' OR w.TransStatus = 'HOLD' THEN w.WipQty ELSE 0 END) AS DECIMAL(18, 2)) AS HoldWipQty,
        COUNT(*) AS LotCount
    FROM [dbo].[CI_LiveWIP] w WITH (NOLOCK)
    WHERE w.WipQty > 0
      AND UPPER(LTRIM(RTRIM(ISNULL(w.EffectiveProcess, '')))) NOT IN ('', 'FNSH', 'FINISH', 'FG')
      AND (@Division IS NULL OR UPPER(LTRIM(RTRIM(w.Division))) = UPPER(@Division))
    GROUP BY LTRIM(RTRIM(w.Division)), LTRIM(RTRIM(w.DeviceCode)), LTRIM(RTRIM(w.EffectiveProcess))
),
ActiveDemand AS (
    SELECT
        LTRIM(RTRIM(d.DeviceCode)) AS DeviceCode,
        d.WeekCode,
        d.DemandPerWeek,
        d.DemandPerDay,
        d.WipMin,
        d.WipMax,
        ROW_NUMBER() OVER (
            PARTITION BY LTRIM(RTRIM(d.DeviceCode))
            ORDER BY
                CASE WHEN d.WeekCode = @CurrentWeekCode THEN 0
                     WHEN d.WeekCode > @CurrentWeekCode THEN 1
                     ELSE 2 END,
                ABS(d.WeekCode - @CurrentWeekCode) ASC
        ) AS rn
    FROM [dbo].[CI_WeeklyDemand] d WITH (NOLOCK)
    WHERE d.WipMax > 0
),
Breaches AS (
    SELECT
        @AlertDate AS AlertDate,
        @AlertHour AS AlertHour,
        a.Division,
        a.DeviceCode,
        a.ProcCode,
        a.ProcName,
        a.Area,
        d.WeekCode,
        d.DemandPerWeek,
        d.DemandPerDay,
        d.WipMin,
        d.WipMax,
        a.ActualWipQty,
        a.QueueWipQty,
        a.InProcessWipQty,
        a.HoldWipQty,
        CAST(a.ActualWipQty - d.WipMax AS DECIMAL(18, 2)) AS ExcessWipQty,
        CAST(ROUND(((a.ActualWipQty - d.WipMax) / d.WipMax) * 100.0, 2) AS DECIMAL(18, 2)) AS ExcessPercent,
        a.LotCount,
        CASE WHEN a.ActualWipQty >= d.WipMax * 2.0 THEN N'CRITICAL' ELSE N'OVER_MAX' END AS AlertSeverity
    FROM ActualAgg a
    INNER JOIN ActiveDemand d ON a.DeviceCode = d.DeviceCode AND d.rn = 1
    WHERE a.ActualWipQty > d.WipMax
)
MERGE INTO [dbo].[CI_WipAlertHistory] AS t
USING Breaches AS s
ON  t.AlertDate = s.AlertDate
AND t.AlertHour = s.AlertHour
AND t.Division = s.Division
AND t.DeviceCode = s.DeviceCode
AND t.ProcCode = s.ProcCode
WHEN MATCHED THEN
    UPDATE SET
        t.ProcName        = s.ProcName,
        t.Area            = s.Area,
        t.WeekCode        = s.WeekCode,
        t.DemandPerWeek   = s.DemandPerWeek,
        t.DemandPerDay    = s.DemandPerDay,
        t.WipMin          = s.WipMin,
        t.WipMax          = s.WipMax,
        t.ActualWipQty    = s.ActualWipQty,
        t.QueueWipQty     = s.QueueWipQty,
        t.InProcessWipQty = s.InProcessWipQty,
        t.HoldWipQty      = s.HoldWipQty,
        t.ExcessWipQty    = s.ExcessWipQty,
        t.ExcessPercent   = s.ExcessPercent,
        t.LotCount        = s.LotCount,
        t.AlertSeverity   = s.AlertSeverity,
        t.RecordedAt      = @Now
WHEN NOT MATCHED THEN
    INSERT (AlertDate, AlertHour, Division, DeviceCode, ProcCode, ProcName, Area, WeekCode,
            DemandPerWeek, DemandPerDay, WipMin, WipMax, ActualWipQty, QueueWipQty,
            InProcessWipQty, HoldWipQty, ExcessWipQty, ExcessPercent, LotCount, AlertSeverity, RecordedAt)
    VALUES (s.AlertDate, s.AlertHour, s.Division, s.DeviceCode, s.ProcCode, s.ProcName, s.Area, s.WeekCode,
            s.DemandPerWeek, s.DemandPerDay, s.WipMin, s.WipMax, s.ActualWipQty, s.QueueWipQty,
            s.InProcessWipQty, s.HoldWipQty, s.ExcessWipQty, s.ExcessPercent, s.LotCount, s.AlertSeverity, @Now);

SELECT @@ROWCOUNT;";

            using var conn = new SqlConnection(_destConnStr);
            await conn.OpenAsync(cancellationToken);
            using var cmd = new SqlCommand(sql, conn) { CommandTimeout = 180 };
            cmd.Parameters.AddWithValue("@Division", string.IsNullOrWhiteSpace(division) ? (object)DBNull.Value : division.Trim());
            var obj = await cmd.ExecuteScalarAsync(cancellationToken);
            int logged = obj != null && obj != DBNull.Value ? Convert.ToInt32(obj) : 0;
            if (logged > 0)
            {
                _logger($"🚨 Logged {logged:N0} WIP Over-Max alert(s) to [dbo].[CI_WipAlertHistory]{(string.IsNullOrWhiteSpace(division) ? "" : $" ({division})")}.");
            }
            return logged;
        }
        catch (Exception ex)
        {
            _logger($"⚠️ Warning evaluating WIP Max alert history: {ex.Message}");
            return 0;
        }
    }
}
