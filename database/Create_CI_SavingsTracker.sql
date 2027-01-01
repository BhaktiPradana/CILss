-- AMCI Project Savings Tracker Schema for CI_LSS
-- Natural primary keys (no artificial identity Id columns)
-- Includes immutable Initial Savings commitment tracking & 12-month rolling forecast metadata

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
        [ProjectID]              NVARCHAR(50)   NOT NULL,
        [ProjectName]            NVARCHAR(300)  NOT NULL,
        [ProjectStatus]          NVARCHAR(100)  NULL,
        [SavingStatus]           NVARCHAR(100)  NULL,
        [ProjectLead]            NVARCHAR(150)  NULL,
        [ProductLine]            NVARCHAR(150)  NULL,
        [Department]             NVARCHAR(150)  NOT NULL,
        [BusinessUnit]           NVARCHAR(150)  NULL,
        [ProductivityRule]       NVARCHAR(200)  NULL,
        [SavingsType]            NVARCHAR(100)  NULL,
        [Site]                   NVARCHAR(50)   NULL,
        [SustainEta]             NVARCHAR(50)   NULL,
        [SdaisStatus]            NVARCHAR(50)   NULL,
        [InitialCommitmentMonth] DATE           NULL,
        [InitialSavingsUsd]      DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [InitialTotal12MUsd]     DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [InitialSourceFile]      NVARCHAR(300)  NULL,
        [ActualMonthsCount]      INT            NOT NULL DEFAULT (0),
        [ForecastMonthsCount]    INT            NOT NULL DEFAULT (0),
        [RunRateSavingsUsd]      DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [PlanTotalUsd]           DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [ActualPriorYearUsd]     DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [ActualYtdUsd]           DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [ForecastRemainingUsd]   DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [ForecastFutureUsd]      DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [TotalActualUsd]         DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [TotalForecastUsd]       DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [TotalSavingsUsd]        DECIMAL(18, 2) NOT NULL DEFAULT (0),
        [FiscalYear]             INT            NOT NULL DEFAULT (2026),
        [ReportMonth]            NVARCHAR(30)   NULL,
        [SourceFile]             NVARCHAR(300)  NULL,
        [LastSyncDate]           DATETIME       NOT NULL DEFAULT (GETDATE()),
        CONSTRAINT [PK_CI_SavingsProject] PRIMARY KEY CLUSTERED ([ProjectID] ASC)
    );
END
ELSE
BEGIN
    IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.CI_SavingsProject') AND name = 'InitialCommitmentMonth')
        ALTER TABLE [dbo].[CI_SavingsProject] ADD [InitialCommitmentMonth] DATE NULL;

    IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.CI_SavingsProject') AND name = 'InitialSavingsUsd')
        ALTER TABLE [dbo].[CI_SavingsProject] ADD [InitialSavingsUsd] DECIMAL(18, 2) NOT NULL DEFAULT (0);

    IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.CI_SavingsProject') AND name = 'InitialTotal12MUsd')
        ALTER TABLE [dbo].[CI_SavingsProject] ADD [InitialTotal12MUsd] DECIMAL(18, 2) NOT NULL DEFAULT (0);

    IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.CI_SavingsProject') AND name = 'InitialSourceFile')
        ALTER TABLE [dbo].[CI_SavingsProject] ADD [InitialSourceFile] NVARCHAR(300) NULL;

    IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.CI_SavingsProject') AND name = 'ActualMonthsCount')
        ALTER TABLE [dbo].[CI_SavingsProject] ADD [ActualMonthsCount] INT NOT NULL DEFAULT (0);

    IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.CI_SavingsProject') AND name = 'ForecastMonthsCount')
        ALTER TABLE [dbo].[CI_SavingsProject] ADD [ForecastMonthsCount] INT NOT NULL DEFAULT (0);
END;

IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'IX_CI_SavingsProject_Department' AND object_id = OBJECT_ID('dbo.CI_SavingsProject'))
BEGIN
    CREATE NONCLUSTERED INDEX [IX_CI_SavingsProject_Department]
        ON [dbo].[CI_SavingsProject] ([Department] ASC, [ProjectStatus] ASC)
        INCLUDE ([ProductLine], [SavingStatus], [InitialCommitmentMonth], [InitialSavingsUsd], [TotalActualUsd], [TotalForecastUsd], [TotalSavingsUsd]);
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
        [IsAutoRolled] BIT            NOT NULL DEFAULT (0),
        [LastSyncDate] DATETIME       NOT NULL DEFAULT (GETDATE()),
        CONSTRAINT [PK_CI_SavingsMonthly] PRIMARY KEY CLUSTERED ([ProjectID] ASC, [PeriodDate] ASC)
    );
END
ELSE
BEGIN
    IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.CI_SavingsMonthly') AND name = 'IsAutoRolled')
        ALTER TABLE [dbo].[CI_SavingsMonthly] ADD [IsAutoRolled] BIT NOT NULL DEFAULT (0);
END;

IF NOT EXISTS (SELECT * FROM sys.indexes WHERE name = 'IX_CI_SavingsMonthly_Period' AND object_id = OBJECT_ID('dbo.CI_SavingsMonthly'))
BEGIN
    CREATE NONCLUSTERED INDEX [IX_CI_SavingsMonthly_Period]
        ON [dbo].[CI_SavingsMonthly] ([PeriodYear] ASC, [PeriodMonth] ASC, [ValueType] ASC)
        INCLUDE ([ProjectID], [AmountUsd]);
END;
