IF OBJECT_ID(N'[__EFMigrationsHistory]') IS NULL
BEGIN
    CREATE TABLE [__EFMigrationsHistory] (
        [MigrationId] nvarchar(150) NOT NULL,
        [ProductVersion] nvarchar(32) NOT NULL,
        CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId])
    );
END;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE TABLE [Tenants] (
        [Id] uniqueidentifier NOT NULL,
        [Key] nvarchar(64) NOT NULL,
        [LegalName] nvarchar(max) NOT NULL,
        [RegistrationNumber] nvarchar(max) NOT NULL,
        CONSTRAINT [PK_Tenants] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE TABLE [Customers] (
        [Id] uniqueidentifier NOT NULL,
        [TenantId] uniqueidentifier NOT NULL,
        [Code] nvarchar(64) NOT NULL,
        [Name] nvarchar(max) NOT NULL,
        CONSTRAINT [PK_Customers] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_Customers_Tenants_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [Tenants] ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE TABLE [Plants] (
        [Id] uniqueidentifier NOT NULL,
        [TenantId] uniqueidentifier NOT NULL,
        [Code] nvarchar(64) NOT NULL,
        CONSTRAINT [PK_Plants] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_Plants_Tenants_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [Tenants] ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE TABLE [SettlementRuns] (
        [Id] uniqueidentifier NOT NULL,
        [TenantId] uniqueidentifier NOT NULL,
        [CustomerId] uniqueidentifier NOT NULL,
        [BillingMonth] date NOT NULL,
        [CreatedAtUtc] datetime2 NOT NULL,
        [GenerationWh] bigint NOT NULL,
        [SurplusWh] bigint NOT NULL,
        CONSTRAINT [PK_SettlementRuns] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_SettlementRuns_Customers_CustomerId] FOREIGN KEY ([CustomerId]) REFERENCES [Customers] ([Id]),
        CONSTRAINT [FK_SettlementRuns_Tenants_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [Tenants] ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE TABLE [GenerationReadings] (
        [Id] uniqueidentifier NOT NULL,
        [TenantId] uniqueidentifier NOT NULL,
        [PlantId] uniqueidentifier NOT NULL,
        [IntervalStartUtc] datetime2 NOT NULL,
        [Version] int NOT NULL,
        [EnergyWh] bigint NOT NULL,
        CONSTRAINT [PK_GenerationReadings] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_GenerationReadings_Plants_PlantId] FOREIGN KEY ([PlantId]) REFERENCES [Plants] ([Id]),
        CONSTRAINT [FK_GenerationReadings_Tenants_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [Tenants] ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE TABLE [Invoices] (
        [Id] uniqueidentifier NOT NULL,
        [TenantId] uniqueidentifier NOT NULL,
        [CustomerId] uniqueidentifier NOT NULL,
        [SettlementRunId] uniqueidentifier NOT NULL,
        [BillingMonth] date NOT NULL,
        [Number] nvarchar(147) NOT NULL,
        [CorrectsInvoiceId] uniqueidentifier NULL,
        [CreatedAtUtc] datetime2 NOT NULL,
        [TotalYen] decimal(18,0) NOT NULL,
        CONSTRAINT [PK_Invoices] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_Invoices_Customers_CustomerId] FOREIGN KEY ([CustomerId]) REFERENCES [Customers] ([Id]),
        CONSTRAINT [FK_Invoices_Invoices_CorrectsInvoiceId] FOREIGN KEY ([CorrectsInvoiceId]) REFERENCES [Invoices] ([Id]),
        CONSTRAINT [FK_Invoices_SettlementRuns_SettlementRunId] FOREIGN KEY ([SettlementRunId]) REFERENCES [SettlementRuns] ([Id]),
        CONSTRAINT [FK_Invoices_Tenants_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [Tenants] ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE TABLE [SettlementIntervals] (
        [Id] uniqueidentifier NOT NULL,
        [TenantId] uniqueidentifier NOT NULL,
        [SettlementRunId] uniqueidentifier NOT NULL,
        [IntervalStartUtc] datetime2 NOT NULL,
        [GenerationWh] bigint NOT NULL,
        [SurplusWh] bigint NOT NULL,
        CONSTRAINT [PK_SettlementIntervals] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_SettlementIntervals_SettlementRuns_SettlementRunId] FOREIGN KEY ([SettlementRunId]) REFERENCES [SettlementRuns] ([Id]),
        CONSTRAINT [FK_SettlementIntervals_Tenants_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [Tenants] ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE TABLE [Approvals] (
        [Id] uniqueidentifier NOT NULL,
        [TenantId] uniqueidentifier NOT NULL,
        [InvoiceId] uniqueidentifier NOT NULL,
        [ApprovedBy] nvarchar(max) NOT NULL,
        [ApprovedAtUtc] datetime2 NOT NULL,
        CONSTRAINT [PK_Approvals] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_Approvals_Invoices_InvoiceId] FOREIGN KEY ([InvoiceId]) REFERENCES [Invoices] ([Id]),
        CONSTRAINT [FK_Approvals_Tenants_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [Tenants] ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE TABLE [InvoiceTaxLines] (
        [Id] uniqueidentifier NOT NULL,
        [TenantId] uniqueidentifier NOT NULL,
        [InvoiceId] uniqueidentifier NOT NULL,
        [TaxRatePercent] int NOT NULL,
        [TaxableAmountYen] decimal(18,0) NOT NULL,
        [TaxYen] decimal(18,0) NOT NULL,
        CONSTRAINT [PK_InvoiceTaxLines] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_InvoiceTaxLines_Invoices_InvoiceId] FOREIGN KEY ([InvoiceId]) REFERENCES [Invoices] ([Id]),
        CONSTRAINT [FK_InvoiceTaxLines_Tenants_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [Tenants] ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE TABLE [Allocations] (
        [Id] uniqueidentifier NOT NULL,
        [TenantId] uniqueidentifier NOT NULL,
        [SettlementRunId] uniqueidentifier NOT NULL,
        [SiteId] uniqueidentifier NOT NULL,
        [IntervalStartUtc] datetime2 NOT NULL,
        [ConsumptionWh] bigint NOT NULL,
        [PpaWh] bigint NOT NULL,
        [TopUpWh] bigint NOT NULL,
        CONSTRAINT [PK_Allocations] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_Allocations_SettlementRuns_SettlementRunId] FOREIGN KEY ([SettlementRunId]) REFERENCES [SettlementRuns] ([Id]),
        CONSTRAINT [FK_Allocations_Tenants_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [Tenants] ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE TABLE [ConsumptionReadings] (
        [Id] uniqueidentifier NOT NULL,
        [TenantId] uniqueidentifier NOT NULL,
        [SiteId] uniqueidentifier NOT NULL,
        [IntervalStartUtc] datetime2 NOT NULL,
        [Version] int NOT NULL,
        [EnergyWh] bigint NOT NULL,
        CONSTRAINT [PK_ConsumptionReadings] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_ConsumptionReadings_Tenants_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [Tenants] ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE TABLE [Contracts] (
        [Id] uniqueidentifier NOT NULL,
        [TenantId] uniqueidentifier NOT NULL,
        [CustomerId] uniqueidentifier NOT NULL,
        [PlantId] uniqueidentifier NOT NULL,
        [PpaUnitPriceYenPerKwh] decimal(9,4) NOT NULL,
        [TopUpUnitPriceYenPerKwh] decimal(9,4) NOT NULL,
        [TaxRatePercent] int NOT NULL,
        [RemainderMode] int NOT NULL,
        [RemainderSiteId] uniqueidentifier NULL,
        CONSTRAINT [PK_Contracts] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_Contracts_RemainderSite] CHECK (([RemainderMode] = 1 AND [RemainderSiteId] IS NOT NULL) OR ([RemainderMode] = 0 AND [RemainderSiteId] IS NULL)),
        CONSTRAINT [FK_Contracts_Customers_CustomerId] FOREIGN KEY ([CustomerId]) REFERENCES [Customers] ([Id]),
        CONSTRAINT [FK_Contracts_Plants_PlantId] FOREIGN KEY ([PlantId]) REFERENCES [Plants] ([Id]),
        CONSTRAINT [FK_Contracts_Tenants_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [Tenants] ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE TABLE [Sites] (
        [Id] uniqueidentifier NOT NULL,
        [TenantId] uniqueidentifier NOT NULL,
        [ContractId] uniqueidentifier NOT NULL,
        [Code] nvarchar(64) NOT NULL,
        [Name] nvarchar(max) NOT NULL,
        CONSTRAINT [PK_Sites] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_Sites_Contracts_ContractId] FOREIGN KEY ([ContractId]) REFERENCES [Contracts] ([Id]),
        CONSTRAINT [FK_Sites_Tenants_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [Tenants] ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE TABLE [FixedRatios] (
        [Id] uniqueidentifier NOT NULL,
        [TenantId] uniqueidentifier NOT NULL,
        [SiteId] uniqueidentifier NOT NULL,
        [BillingMonth] date NOT NULL,
        [Ratio] decimal(7,6) NOT NULL,
        CONSTRAINT [PK_FixedRatios] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_FixedRatios_Sites_SiteId] FOREIGN KEY ([SiteId]) REFERENCES [Sites] ([Id]),
        CONSTRAINT [FK_FixedRatios_Tenants_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [Tenants] ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE TABLE [InvoiceLines] (
        [Id] uniqueidentifier NOT NULL,
        [TenantId] uniqueidentifier NOT NULL,
        [InvoiceId] uniqueidentifier NOT NULL,
        [SiteId] uniqueidentifier NOT NULL,
        [Kind] int NOT NULL,
        [Description] nvarchar(max) NOT NULL,
        [EnergyWh] bigint NOT NULL,
        [UnitPriceYenPerKwh] decimal(9,4) NOT NULL,
        [TaxRatePercent] int NOT NULL,
        [AmountYen] decimal(18,0) NOT NULL,
        CONSTRAINT [PK_InvoiceLines] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_InvoiceLines_Invoices_InvoiceId] FOREIGN KEY ([InvoiceId]) REFERENCES [Invoices] ([Id]),
        CONSTRAINT [FK_InvoiceLines_Sites_SiteId] FOREIGN KEY ([SiteId]) REFERENCES [Sites] ([Id]),
        CONSTRAINT [FK_InvoiceLines_Tenants_TenantId] FOREIGN KEY ([TenantId]) REFERENCES [Tenants] ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Allocations_SettlementRunId_SiteId_IntervalStartUtc] ON [Allocations] ([SettlementRunId], [SiteId], [IntervalStartUtc]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE INDEX [IX_Allocations_SiteId] ON [Allocations] ([SiteId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE INDEX [IX_Allocations_TenantId] ON [Allocations] ([TenantId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Approvals_InvoiceId] ON [Approvals] ([InvoiceId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE INDEX [IX_Approvals_TenantId] ON [Approvals] ([TenantId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE UNIQUE INDEX [IX_ConsumptionReadings_SiteId_IntervalStartUtc_Version] ON [ConsumptionReadings] ([SiteId], [IntervalStartUtc], [Version]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE INDEX [IX_ConsumptionReadings_TenantId] ON [ConsumptionReadings] ([TenantId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Contracts_CustomerId] ON [Contracts] ([CustomerId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE INDEX [IX_Contracts_PlantId] ON [Contracts] ([PlantId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE INDEX [IX_Contracts_RemainderSiteId] ON [Contracts] ([RemainderSiteId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE INDEX [IX_Contracts_TenantId] ON [Contracts] ([TenantId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Customers_TenantId_Code] ON [Customers] ([TenantId], [Code]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE UNIQUE INDEX [IX_FixedRatios_SiteId_BillingMonth] ON [FixedRatios] ([SiteId], [BillingMonth]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE INDEX [IX_FixedRatios_TenantId] ON [FixedRatios] ([TenantId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE UNIQUE INDEX [IX_GenerationReadings_PlantId_IntervalStartUtc_Version] ON [GenerationReadings] ([PlantId], [IntervalStartUtc], [Version]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE INDEX [IX_GenerationReadings_TenantId] ON [GenerationReadings] ([TenantId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE UNIQUE INDEX [IX_InvoiceLines_InvoiceId_SiteId_Kind] ON [InvoiceLines] ([InvoiceId], [SiteId], [Kind]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE INDEX [IX_InvoiceLines_SiteId] ON [InvoiceLines] ([SiteId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE INDEX [IX_InvoiceLines_TenantId] ON [InvoiceLines] ([TenantId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE INDEX [IX_Invoices_CorrectsInvoiceId] ON [Invoices] ([CorrectsInvoiceId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE INDEX [IX_Invoices_CustomerId] ON [Invoices] ([CustomerId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE INDEX [IX_Invoices_SettlementRunId] ON [Invoices] ([SettlementRunId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Invoices_TenantId_Number] ON [Invoices] ([TenantId], [Number]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE UNIQUE INDEX [IX_InvoiceTaxLines_InvoiceId_TaxRatePercent] ON [InvoiceTaxLines] ([InvoiceId], [TaxRatePercent]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE INDEX [IX_InvoiceTaxLines_TenantId] ON [InvoiceTaxLines] ([TenantId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Plants_TenantId_Code] ON [Plants] ([TenantId], [Code]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE UNIQUE INDEX [IX_SettlementIntervals_SettlementRunId_IntervalStartUtc] ON [SettlementIntervals] ([SettlementRunId], [IntervalStartUtc]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE INDEX [IX_SettlementIntervals_TenantId] ON [SettlementIntervals] ([TenantId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE INDEX [IX_SettlementRuns_CustomerId] ON [SettlementRuns] ([CustomerId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE INDEX [IX_SettlementRuns_TenantId] ON [SettlementRuns] ([TenantId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Sites_ContractId_Code] ON [Sites] ([ContractId], [Code]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE INDEX [IX_Sites_TenantId] ON [Sites] ([TenantId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Tenants_Key] ON [Tenants] ([Key]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    ALTER TABLE [Allocations] ADD CONSTRAINT [FK_Allocations_Sites_SiteId] FOREIGN KEY ([SiteId]) REFERENCES [Sites] ([Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    ALTER TABLE [ConsumptionReadings] ADD CONSTRAINT [FK_ConsumptionReadings_Sites_SiteId] FOREIGN KEY ([SiteId]) REFERENCES [Sites] ([Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    ALTER TABLE [Contracts] ADD CONSTRAINT [FK_Contracts_Sites_RemainderSiteId] FOREIGN KEY ([RemainderSiteId]) REFERENCES [Sites] ([Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213224400_Initial'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261213224400_Initial', N'10.0.15');
END;

COMMIT;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261217224211_EnableSnapshotIsolation'
)
BEGIN
    ALTER DATABASE CURRENT SET ALLOW_SNAPSHOT_ISOLATION ON
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261217224211_EnableSnapshotIsolation'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261217224211_EnableSnapshotIsolation', N'10.0.15');
END;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [Allocations] DROP CONSTRAINT [FK_Allocations_SettlementRuns_SettlementRunId];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [Allocations] DROP CONSTRAINT [FK_Allocations_Sites_SiteId];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [Approvals] DROP CONSTRAINT [FK_Approvals_Invoices_InvoiceId];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [ConsumptionReadings] DROP CONSTRAINT [FK_ConsumptionReadings_Sites_SiteId];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [Contracts] DROP CONSTRAINT [FK_Contracts_Customers_CustomerId];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [Contracts] DROP CONSTRAINT [FK_Contracts_Plants_PlantId];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [Contracts] DROP CONSTRAINT [FK_Contracts_Sites_RemainderSiteId];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [FixedRatios] DROP CONSTRAINT [FK_FixedRatios_Sites_SiteId];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [GenerationReadings] DROP CONSTRAINT [FK_GenerationReadings_Plants_PlantId];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [InvoiceLines] DROP CONSTRAINT [FK_InvoiceLines_Invoices_InvoiceId];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [InvoiceLines] DROP CONSTRAINT [FK_InvoiceLines_Sites_SiteId];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [Invoices] DROP CONSTRAINT [FK_Invoices_Customers_CustomerId];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [Invoices] DROP CONSTRAINT [FK_Invoices_Invoices_CorrectsInvoiceId];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [Invoices] DROP CONSTRAINT [FK_Invoices_SettlementRuns_SettlementRunId];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [InvoiceTaxLines] DROP CONSTRAINT [FK_InvoiceTaxLines_Invoices_InvoiceId];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [SettlementIntervals] DROP CONSTRAINT [FK_SettlementIntervals_SettlementRuns_SettlementRunId];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [SettlementRuns] DROP CONSTRAINT [FK_SettlementRuns_Customers_CustomerId];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [Sites] DROP CONSTRAINT [FK_Sites_Contracts_ContractId];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    DROP INDEX [IX_Sites_TenantId] ON [Sites];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    DROP INDEX [IX_SettlementRuns_CustomerId] ON [SettlementRuns];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    DROP INDEX [IX_SettlementRuns_TenantId] ON [SettlementRuns];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    DROP INDEX [IX_SettlementIntervals_TenantId] ON [SettlementIntervals];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    DROP INDEX [IX_InvoiceTaxLines_TenantId] ON [InvoiceTaxLines];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    DROP INDEX [IX_Invoices_CorrectsInvoiceId] ON [Invoices];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    DROP INDEX [IX_Invoices_CustomerId] ON [Invoices];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    DROP INDEX [IX_Invoices_SettlementRunId] ON [Invoices];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    DROP INDEX [IX_InvoiceLines_SiteId] ON [InvoiceLines];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    DROP INDEX [IX_InvoiceLines_TenantId] ON [InvoiceLines];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    DROP INDEX [IX_GenerationReadings_TenantId] ON [GenerationReadings];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    DROP INDEX [IX_FixedRatios_TenantId] ON [FixedRatios];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    DROP INDEX [IX_Contracts_PlantId] ON [Contracts];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    DROP INDEX [IX_Contracts_RemainderSiteId] ON [Contracts];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    DROP INDEX [IX_Contracts_TenantId] ON [Contracts];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    DROP INDEX [IX_ConsumptionReadings_TenantId] ON [ConsumptionReadings];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    DROP INDEX [IX_Approvals_TenantId] ON [Approvals];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    DROP INDEX [IX_Allocations_SiteId] ON [Allocations];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    DROP INDEX [IX_Allocations_TenantId] ON [Allocations];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [Sites] ADD CONSTRAINT [AK_Sites_ContractId_Id] UNIQUE ([ContractId], [Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [Sites] ADD CONSTRAINT [AK_Sites_TenantId_Id] UNIQUE ([TenantId], [Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [SettlementRuns] ADD CONSTRAINT [AK_SettlementRuns_TenantId_Id] UNIQUE ([TenantId], [Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [Plants] ADD CONSTRAINT [AK_Plants_TenantId_Id] UNIQUE ([TenantId], [Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [Invoices] ADD CONSTRAINT [AK_Invoices_TenantId_Id] UNIQUE ([TenantId], [Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [Customers] ADD CONSTRAINT [AK_Customers_TenantId_Id] UNIQUE ([TenantId], [Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [Contracts] ADD CONSTRAINT [AK_Contracts_TenantId_Id] UNIQUE ([TenantId], [Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    CREATE INDEX [IX_Sites_TenantId_ContractId] ON [Sites] ([TenantId], [ContractId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    CREATE INDEX [IX_SettlementRuns_TenantId_CustomerId] ON [SettlementRuns] ([TenantId], [CustomerId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    CREATE INDEX [IX_SettlementIntervals_TenantId_SettlementRunId] ON [SettlementIntervals] ([TenantId], [SettlementRunId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    CREATE INDEX [IX_InvoiceTaxLines_TenantId_InvoiceId] ON [InvoiceTaxLines] ([TenantId], [InvoiceId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    CREATE INDEX [IX_Invoices_TenantId_CorrectsInvoiceId] ON [Invoices] ([TenantId], [CorrectsInvoiceId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    CREATE INDEX [IX_Invoices_TenantId_CustomerId] ON [Invoices] ([TenantId], [CustomerId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    CREATE INDEX [IX_Invoices_TenantId_SettlementRunId] ON [Invoices] ([TenantId], [SettlementRunId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    CREATE INDEX [IX_InvoiceLines_TenantId_InvoiceId] ON [InvoiceLines] ([TenantId], [InvoiceId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    CREATE INDEX [IX_InvoiceLines_TenantId_SiteId] ON [InvoiceLines] ([TenantId], [SiteId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    CREATE INDEX [IX_GenerationReadings_TenantId_PlantId] ON [GenerationReadings] ([TenantId], [PlantId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    CREATE INDEX [IX_FixedRatios_TenantId_SiteId] ON [FixedRatios] ([TenantId], [SiteId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    CREATE INDEX [IX_Contracts_Id_RemainderSiteId] ON [Contracts] ([Id], [RemainderSiteId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    CREATE INDEX [IX_Contracts_TenantId_CustomerId] ON [Contracts] ([TenantId], [CustomerId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    CREATE INDEX [IX_Contracts_TenantId_PlantId] ON [Contracts] ([TenantId], [PlantId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    CREATE INDEX [IX_ConsumptionReadings_TenantId_SiteId] ON [ConsumptionReadings] ([TenantId], [SiteId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    CREATE INDEX [IX_Approvals_TenantId_InvoiceId] ON [Approvals] ([TenantId], [InvoiceId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    CREATE INDEX [IX_Allocations_TenantId_SettlementRunId] ON [Allocations] ([TenantId], [SettlementRunId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    CREATE INDEX [IX_Allocations_TenantId_SiteId] ON [Allocations] ([TenantId], [SiteId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [Allocations] ADD CONSTRAINT [FK_Allocations_SettlementRuns_TenantId_SettlementRunId] FOREIGN KEY ([TenantId], [SettlementRunId]) REFERENCES [SettlementRuns] ([TenantId], [Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [Allocations] ADD CONSTRAINT [FK_Allocations_Sites_TenantId_SiteId] FOREIGN KEY ([TenantId], [SiteId]) REFERENCES [Sites] ([TenantId], [Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [Approvals] ADD CONSTRAINT [FK_Approvals_Invoices_TenantId_InvoiceId] FOREIGN KEY ([TenantId], [InvoiceId]) REFERENCES [Invoices] ([TenantId], [Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [ConsumptionReadings] ADD CONSTRAINT [FK_ConsumptionReadings_Sites_TenantId_SiteId] FOREIGN KEY ([TenantId], [SiteId]) REFERENCES [Sites] ([TenantId], [Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [Contracts] ADD CONSTRAINT [FK_Contracts_Customers_TenantId_CustomerId] FOREIGN KEY ([TenantId], [CustomerId]) REFERENCES [Customers] ([TenantId], [Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [Contracts] ADD CONSTRAINT [FK_Contracts_Plants_TenantId_PlantId] FOREIGN KEY ([TenantId], [PlantId]) REFERENCES [Plants] ([TenantId], [Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [Contracts] ADD CONSTRAINT [FK_Contracts_Sites_Id_RemainderSiteId] FOREIGN KEY ([Id], [RemainderSiteId]) REFERENCES [Sites] ([ContractId], [Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [FixedRatios] ADD CONSTRAINT [FK_FixedRatios_Sites_TenantId_SiteId] FOREIGN KEY ([TenantId], [SiteId]) REFERENCES [Sites] ([TenantId], [Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [GenerationReadings] ADD CONSTRAINT [FK_GenerationReadings_Plants_TenantId_PlantId] FOREIGN KEY ([TenantId], [PlantId]) REFERENCES [Plants] ([TenantId], [Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [InvoiceLines] ADD CONSTRAINT [FK_InvoiceLines_Invoices_TenantId_InvoiceId] FOREIGN KEY ([TenantId], [InvoiceId]) REFERENCES [Invoices] ([TenantId], [Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [InvoiceLines] ADD CONSTRAINT [FK_InvoiceLines_Sites_TenantId_SiteId] FOREIGN KEY ([TenantId], [SiteId]) REFERENCES [Sites] ([TenantId], [Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [Invoices] ADD CONSTRAINT [FK_Invoices_Customers_TenantId_CustomerId] FOREIGN KEY ([TenantId], [CustomerId]) REFERENCES [Customers] ([TenantId], [Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [Invoices] ADD CONSTRAINT [FK_Invoices_Invoices_TenantId_CorrectsInvoiceId] FOREIGN KEY ([TenantId], [CorrectsInvoiceId]) REFERENCES [Invoices] ([TenantId], [Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [Invoices] ADD CONSTRAINT [FK_Invoices_SettlementRuns_TenantId_SettlementRunId] FOREIGN KEY ([TenantId], [SettlementRunId]) REFERENCES [SettlementRuns] ([TenantId], [Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [InvoiceTaxLines] ADD CONSTRAINT [FK_InvoiceTaxLines_Invoices_TenantId_InvoiceId] FOREIGN KEY ([TenantId], [InvoiceId]) REFERENCES [Invoices] ([TenantId], [Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [SettlementIntervals] ADD CONSTRAINT [FK_SettlementIntervals_SettlementRuns_TenantId_SettlementRunId] FOREIGN KEY ([TenantId], [SettlementRunId]) REFERENCES [SettlementRuns] ([TenantId], [Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [SettlementRuns] ADD CONSTRAINT [FK_SettlementRuns_Customers_TenantId_CustomerId] FOREIGN KEY ([TenantId], [CustomerId]) REFERENCES [Customers] ([TenantId], [Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    ALTER TABLE [Sites] ADD CONSTRAINT [FK_Sites_Contracts_TenantId_ContractId] FOREIGN KEY ([TenantId], [ContractId]) REFERENCES [Contracts] ([TenantId], [Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219173425_TenantScopedReferences'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261219173425_TenantScopedReferences', N'10.0.15');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219174030_OneCorrectionPerInvoice'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_Invoices_CorrectsInvoiceId] ON [Invoices] ([CorrectsInvoiceId]) WHERE [CorrectsInvoiceId] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261219174030_OneCorrectionPerInvoice'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261219174030_OneCorrectionPerInvoice', N'10.0.15');
END;

COMMIT;
GO

