-- AMCI Project Savings Tracker Schema for CI_LSS
-- Natural primary keys (no artificial identity Id columns)

IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'CI_SavingsProductLineMap' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE [dbo].[CI_SavingsProductLineMap] (
        [ProductLine]   NVARCHAR(150) NOT NULL,
        [BusinessUnit]  NVARCHAR(150) NULL,
        [Department]    NVARCHAR(150) NOT NULL,
        [LastSyncDate]  DATETIME      NOT NULL DEFAULT (GETDATE()),
        CONSTRAINT [PK_CI_SavingsProductLineMap] PRIMARY KEY CLUSTERED ([ProductLine] ASC)
    );
END;

IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'CI_SavingsProject' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE [dbo].[CI_SavingsProject] (
        [ProjectID]            NVARCHAR(50)   NOT NULL,
        [ProjectName]          NVARCHAR(300)  NOT NULL,
        [ProjectStatus]        NVARCHAR(100)  NULL,
        [SavingStatus]         NVARCHAR(100)  NULL,
        [ProjectLead]          NVARCHAR(150)  NULL,
        [ProductLine]          NVARCHAR(150)  NULL,
        [Department]           NVARCHAR(150)  NOT NULL,
        [BusinessUnit]         NVARCHAR(150)  NULL,
        [ProductivityRule]     NVARCHAR(200)  NULL,
        [SavingsType]          NVARCHAR(100)  NULL,
        [Site]                 NVARCHAR(50)   NULL,
        [SustainEta]           NVARCHAR(50)   NULL,
        [SdaisStatus]          NVARCHAR(50)   NULL,
        [RunRateSavingsUsd]    DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [PlanTotalUsd]         DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [ActualPriorYearUsd]   DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [ActualYtdUsd]         DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [ForecastRemainingUsd] DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [ForecastFutureUsd]    DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [TotalActualUsd]       DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [TotalForecastUsd]     DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [TotalSavingsUsd]      DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [FiscalYear]           INT            NOT NULL DEFAULT (2026),
        [ReportMonth]          NVARCHAR(30)   NULL,
        [SourceFile]           NVARCHAR(300)  NULL,
        [LastSyncDate]         DATETIME       NOT NULL DEFAULT (GETDATE()),
        CONSTRAINT [PK_CI_SavingsProject] PRIMARY KEY CLUSTERED ([ProjectID] ASC)
    );
END;

IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'IX_CI_SavingsProject_Department' AND object_id = OBJECT_ID('dbo.CI_SavingsProject'))
BEGIN
    CREATE NONCLUSTERED INDEX [IX_CI_SavingsProject_Department]
        ON [dbo].[CI_SavingsProject] ([Department] ASC, [ProjectStatus] ASC)
        INCLUDE ([ProductLine], [SavingStatus], [TotalActualUsd], [TotalForecastUsd], [TotalSavingsUsd]);
END;

IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'CI_SavingsMonthly' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE [dbo].[CI_SavingsMonthly] (
        [ProjectID]    NVARCHAR(50)   NOT NULL,
        [PeriodDate]   DATE           NOT NULL,
        [PeriodYear]   INT            NOT NULL,
        [PeriodMonth]  INT            NOT NULL,
        [ValueType]    NVARCHAR(20)   NOT NULL, -- 'ACTUAL' or 'FCST'
        [AmountUsd]    DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [LastSyncDate] DATETIME       NOT NULL DEFAULT (GETDATE()),
        CONSTRAINT [PK_CI_SavingsMonthly] PRIMARY KEY CLUSTERED ([ProjectID] ASC, [PeriodDate] ASC)
    );
END;

IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'IX_CI_SavingsMonthly_Period' AND object_id = OBJECT_ID('dbo.CI_SavingsMonthly'))
BEGIN
    CREATE NONCLUSTERED INDEX [IX_CI_SavingsMonthly_Period]
        ON [dbo].[CI_SavingsMonthly] ([PeriodYear] ASC, [PeriodMonth] ASC, [ValueType] ASC)
        INCLUDE ([ProjectID], [AmountUsd]);
END;
