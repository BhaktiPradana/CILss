USE [CI_LSS];
GO

-- Monthly Yield, Rework & Reclaim snapshot per Division / Device (Jan 2026 onwards)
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

    CREATE NONCLUSTERED INDEX IX_CI_QualityMonthly_Device
        ON dbo.CI_QualityMonthly (DeviceCode);
END;
GO
