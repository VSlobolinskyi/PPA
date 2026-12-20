using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PpaSettlement.Core;
using PpaSettlement.Data.Entities;
using PpaSettlement.IntegrationTests.Commands;
using PpaSettlement.IntegrationTests.Fixtures;

namespace PpaSettlement.IntegrationTests.Tenancy;

/// <summary>
/// SPEC.md rule T1's second layer: each reference between tenant-owned records names the row's own tenant with the
/// id, so the database refuses a row of tenant A that names tenant B's row, whatever code writes it, and a contract
/// whose designated site is another contract's; and rule I5's: the database refuses a second invoice correcting one.
/// </summary>
[Trait("Kind", "integration")]
[Collection(SqlServerCollection.Name)]
public sealed class TenantKeysTests(TenantKeysChain chain) : IClassFixture<TenantKeysChain>
{
    /// <summary>The cases' names, one per reference, and the 19th.</summary>
    public static TheoryData<string> References => [.. Cases.Keys];

    /// <summary>
    /// The 18 references, each one row of tenant A naming tenant B's record of that kind, and a 19th, a contract of
    /// tenant A whose designated site is a site of another of tenant A's contracts. Each row is written outside the
    /// commands, through a context set to tenant A, and refused with SQL Server's error 547 naming that reference's
    /// constraint as the model holds it; the tables are unchanged. Each row's other references name tenant A's own
    /// rows, and its unique keys new values (the case names the one it avoids), so it meets the foreign key alone.
    /// </summary>
    [Theory]
    [MemberData(nameof(References))]
    public async Task ReferenceAcrossTenantsIsRefused(string reference)
    {
        var cancel = TestContext.Current.CancellationToken;
        var @case = Cases[reference];
        var database = chain.Database;
        var before = await database.TableStatesAsync(cancel);

        await using (var context = database.NewContext(chain.A.Id))
        {
            context.Add(@case.Row(chain));
            var refused = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(cancel));

            var constraint = ConstraintOf(context.Model, @case.Record, @case.Key);
            var error = Assert.IsType<SqlException>(refused.InnerException);
            Assert.Equal(547, error.Number);
            Assert.Contains($"constraint \"{constraint}\"", error.Message, StringComparison.Ordinal);
            TestContext.Current.TestOutputHelper?.WriteLine(
                $"{reference}: refused with {error.Number} on {constraint}; its row avoids {@case.Avoids}.");
        }

        Assert.Equal(before, await database.TableStatesAsync(cancel));
    }

    /// <summary>
    /// SPEC.md rule I5: at most one invoice corrects any one invoice. A second invoice of tenant A naming as its
    /// <c>CorrectsInvoiceId</c> the invoice that tenant A's seeded correction already names, written outside the
    /// commands with a new number, is refused with SQL Server's error 2601 naming the unique index on
    /// <c>CorrectsInvoiceId</c> as the model holds it; the tables are unchanged.
    /// </summary>
    [Fact]
    public async Task SecondCorrectionOfOneInvoiceIsRefused()
    {
        var cancel = TestContext.Current.CancellationToken;
        var database = chain.Database;
        Guid corrected;
        await using (var read = database.NewContext(chain.A.Id))
        {
            corrected = await read.Invoices.Where(i => i.CorrectsInvoiceId != null)
                .Select(i => i.CorrectsInvoiceId!.Value).SingleAsync(cancel);
        }
        var before = await database.TableStatesAsync(cancel);

        await using (var context = database.NewContext(chain.A.Id))
        {
            context.Invoices.Add(NewInvoice(chain, chain.A.Customer, chain.RunA, corrected));
            var refused = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(cancel));

            var index = context.Model.FindEntityType(typeof(Invoice))!.GetIndexes()
                .Single(i => i.Properties.Select(p => p.Name).SequenceEqual([nameof(Invoice.CorrectsInvoiceId)]))
                .GetDatabaseName();
            var error = Assert.IsType<SqlException>(refused.InnerException);
            Assert.Equal(2601, error.Number);
            Assert.Contains($"unique index '{index}'", error.Message, StringComparison.Ordinal);
            TestContext.Current.TestOutputHelper?.WriteLine($"A second correction of one invoice: refused with {error.Number} on {index}.");
        }

        Assert.Equal(before, await database.TableStatesAsync(cancel));
    }

    /// <summary>The name of <paramref name="record"/>'s foreign key on exactly <paramref name="key"/>, in the model.</summary>
    private static string ConstraintOf(Microsoft.EntityFrameworkCore.Metadata.IModel model, Type record, string[] key) =>
        model.FindEntityType(record)!.GetForeignKeys()
            .Single(fk => fk.Properties.Select(p => p.Name).SequenceEqual(key))
            .GetConstraintName()!;

    /// <summary>
    /// One case: the record written, the foreign key it must meet, the row (its other references naming tenant A's own
    /// rows), and the unique key its values avoid, so it meets the foreign key alone and never a unique key first.
    /// </summary>
    private sealed record Case(Type Record, string[] Key, string Avoids, Func<TenantKeysChain, object> Row);

    /// <summary>A half-hour and a month the seed writes nothing for: its readings and runs are of November 2026.</summary>
    private static readonly DateTime NewInterval = new(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static readonly DateOnly NewMonth = new(2027, 1, 1);

    private static readonly Dictionary<string, Case> Cases = new(StringComparer.Ordinal)
    {
        ["Contract.CustomerId"] = new(typeof(Contract), [nameof(Contract.TenantId), nameof(Contract.CustomerId)],
            "Contract's CustomerId: tenant B's customer has no contract",
            c => NewContract(c, c.CustomerWithoutContractB, c.A.Plant, null)),
        ["Contract.PlantId"] = new(typeof(Contract), [nameof(Contract.TenantId), nameof(Contract.PlantId)],
            "Contract's CustomerId: tenant A's customer has no contract",
            c => NewContract(c, c.CustomerWithoutContractA, c.B.Plant, null)),
        ["Contract.RemainderSiteId"] = new(typeof(Contract), [nameof(Contract.Id), nameof(Contract.RemainderSiteId)],
            "Contract's CustomerId: tenant A's customer has no contract",
            c => NewContract(c, c.CustomerWithoutContractA, c.A.Plant, c.B.Site)),
        ["Site.ContractId"] = new(typeof(Site), [nameof(Site.TenantId), nameof(Site.ContractId)],
            "Site's (ContractId, Code): a code no site of the contract has",
            c => new Site { Id = Guid.NewGuid(), TenantId = c.A.Id, ContractId = c.ContractB, Code = "S90", Name = "Site S90 (synthetic)" }),
        ["FixedRatio.SiteId"] = new(typeof(FixedRatio), [nameof(FixedRatio.TenantId), nameof(FixedRatio.SiteId)],
            "FixedRatio's (SiteId, BillingMonth): a month the seed wrote no ratio for",
            c => new FixedRatio { Id = Guid.NewGuid(), TenantId = c.A.Id, SiteId = c.B.Site, BillingMonth = NewMonth, Ratio = 0.5m }),
        ["GenerationReading.PlantId"] = new(typeof(GenerationReading),
            [nameof(GenerationReading.TenantId), nameof(GenerationReading.PlantId)],
            "GenerationReading's (PlantId, IntervalStartUtc, Version): a half-hour the seed wrote no reading for",
            c => new GenerationReading
            {
                Id = Guid.NewGuid(),
                TenantId = c.A.Id,
                PlantId = c.B.Plant,
                IntervalStartUtc = NewInterval,
                Version = 1,
                EnergyWh = 100,
            }),
        ["ConsumptionReading.SiteId"] = new(typeof(ConsumptionReading),
            [nameof(ConsumptionReading.TenantId), nameof(ConsumptionReading.SiteId)],
            "ConsumptionReading's (SiteId, IntervalStartUtc, Version): a half-hour the seed wrote no reading for",
            c => new ConsumptionReading
            {
                Id = Guid.NewGuid(),
                TenantId = c.A.Id,
                SiteId = c.B.Site,
                IntervalStartUtc = NewInterval,
                Version = 1,
                EnergyWh = 100,
            }),
        ["SettlementRun.CustomerId"] = new(typeof(SettlementRun),
            [nameof(SettlementRun.TenantId), nameof(SettlementRun.CustomerId)],
            "SettlementRun's (TenantId, Id): a new id",
            c => new SettlementRun
            {
                Id = Guid.NewGuid(),
                TenantId = c.A.Id,
                CustomerId = c.B.Customer,
                BillingMonth = NewMonth,
                CreatedAtUtc = NewInterval,
                GenerationWh = 0,
                SurplusWh = 0,
            }),
        ["SettlementInterval.SettlementRunId"] = new(typeof(SettlementInterval),
            [nameof(SettlementInterval.TenantId), nameof(SettlementInterval.SettlementRunId)],
            "SettlementInterval's (SettlementRunId, IntervalStartUtc): a half-hour outside the run's month",
            c => new SettlementInterval
            {
                Id = Guid.NewGuid(),
                TenantId = c.A.Id,
                SettlementRunId = c.RunB,
                IntervalStartUtc = NewInterval,
                GenerationWh = 0,
                SurplusWh = 0,
            }),
        ["Allocation.SettlementRunId"] = new(typeof(Allocation),
            [nameof(Allocation.TenantId), nameof(Allocation.SettlementRunId)],
            "Allocation's (SettlementRunId, SiteId, IntervalStartUtc): a half-hour outside the run's month",
            c => NewAllocation(c, c.RunB, c.A.Site)),
        ["Allocation.SiteId"] = new(typeof(Allocation), [nameof(Allocation.TenantId), nameof(Allocation.SiteId)],
            "Allocation's (SettlementRunId, SiteId, IntervalStartUtc): a half-hour outside the run's month",
            c => NewAllocation(c, c.RunA, c.B.Site)),
        ["Invoice.CustomerId"] = new(typeof(Invoice), [nameof(Invoice.TenantId), nameof(Invoice.CustomerId)],
            "Invoice's (TenantId, Number): a new number",
            c => NewInvoice(c, c.B.Customer, c.RunA, null)),
        ["Invoice.SettlementRunId"] = new(typeof(Invoice), [nameof(Invoice.TenantId), nameof(Invoice.SettlementRunId)],
            "Invoice's (TenantId, Number): a new number",
            c => NewInvoice(c, c.A.Customer, c.RunB, null)),
        ["Invoice.CorrectsInvoiceId"] = new(typeof(Invoice), [nameof(Invoice.TenantId), nameof(Invoice.CorrectsInvoiceId)],
            "Invoice's (TenantId, Number): a new number; and the invoice it names, tenant B's draft, no invoice corrects",
            c => NewInvoice(c, c.A.Customer, c.RunA, c.DraftB)),
        ["InvoiceLine.InvoiceId"] = new(typeof(InvoiceLine), [nameof(InvoiceLine.TenantId), nameof(InvoiceLine.InvoiceId)],
            "InvoiceLine's (InvoiceId, SiteId, Kind): tenant B's draft has no line",
            c => NewLine(c, c.DraftB, c.A.Site)),
        ["InvoiceLine.SiteId"] = new(typeof(InvoiceLine), [nameof(InvoiceLine.TenantId), nameof(InvoiceLine.SiteId)],
            "InvoiceLine's (InvoiceId, SiteId, Kind): no line of the invoice names tenant B's site",
            c => NewLine(c, c.InvoiceA, c.B.Site)),
        ["InvoiceTaxLine.InvoiceId"] = new(typeof(InvoiceTaxLine),
            [nameof(InvoiceTaxLine.TenantId), nameof(InvoiceTaxLine.InvoiceId)],
            "InvoiceTaxLine's (InvoiceId, TaxRatePercent): tenant B's draft has no tax line",
            c => new InvoiceTaxLine
            {
                Id = Guid.NewGuid(),
                TenantId = c.A.Id,
                InvoiceId = c.DraftB,
                TaxRatePercent = 10,
                TaxableAmountYen = 0m,
                TaxYen = 0m,
            }),
        ["Approval.InvoiceId"] = new(typeof(Approval), [nameof(Approval.TenantId), nameof(Approval.InvoiceId)],
            "Approval's InvoiceId: tenant B's draft has no approval",
            c => new Approval
            {
                Id = Guid.NewGuid(),
                TenantId = c.A.Id,
                InvoiceId = c.DraftB,
                ApprovedBy = "Approver (synthetic)",
                ApprovedAtUtc = NewInterval,
            }),
        ["Contract.RemainderSiteId of another contract"] = new(typeof(Contract),
            [nameof(Contract.Id), nameof(Contract.RemainderSiteId)],
            "Contract's CustomerId: tenant A's customer has no contract",
            c => NewContract(c, c.CustomerWithoutContractA, c.A.Plant, c.SecondContractSiteA)),
    };

    /// <summary>A contract of tenant A; with a site, in <c>DesignatedSite</c> mode, so the check constraint holds.</summary>
    private static Contract NewContract(TenantKeysChain c, Guid customer, Guid plant, Guid? site) => new()
    {
        Id = Guid.NewGuid(),
        TenantId = c.A.Id,
        CustomerId = customer,
        PlantId = plant,
        PpaUnitPriceYenPerKwh = 18.40m,
        TopUpUnitPriceYenPerKwh = 24.85m,
        TaxRatePercent = 10,
        RemainderMode = site is null ? RemainderMode.LargestRemainder : RemainderMode.DesignatedSite,
        RemainderSiteId = site,
    };

    private static Allocation NewAllocation(TenantKeysChain c, Guid run, Guid site) => new()
    {
        Id = Guid.NewGuid(),
        TenantId = c.A.Id,
        SettlementRunId = run,
        SiteId = site,
        IntervalStartUtc = NewInterval,
        ConsumptionWh = 0,
        PpaWh = 0,
        TopUpWh = 0,
    };

    private static Invoice NewInvoice(TenantKeysChain c, Guid customer, Guid run, Guid? corrects) => new()
    {
        Id = Guid.NewGuid(),
        TenantId = c.A.Id,
        CustomerId = customer,
        SettlementRunId = run,
        BillingMonth = NewMonth,
        Number = "tenant-a-202701-C01-1",
        CorrectsInvoiceId = corrects,
        CreatedAtUtc = NewInterval,
        TotalYen = 0m,
    };

    private static InvoiceLine NewLine(TenantKeysChain c, Guid invoice, Guid site) => new()
    {
        Id = Guid.NewGuid(),
        TenantId = c.A.Id,
        InvoiceId = invoice,
        SiteId = site,
        Kind = LineKind.Ppa,
        Description = "Electricity, PPA share (synthetic)",
        EnergyWh = 0,
        UnitPriceYenPerKwh = 18.40m,
        TaxRatePercent = 10,
        AmountYen = 0m,
    };
}

/// <summary>
/// A database the seed's whole chain fills, once for <see cref="TenantKeysTests"/>, with the rows its cases name added
/// before any case reads a table: on tenant B's side a customer with no contract and a draft invoice with no line,
/// approval or correction; on tenant A's side a customer with no contract, and a second customer with a contract and
/// one site. Each case's row is refused, so no case sees another's write. Dropped after the class's last case.
/// </summary>
public sealed class TenantKeysChain(SqlServerFixture sql) : IAsyncLifetime
{
    /// <summary>The database. Its connection string holds the password: never print it.</summary>
    public TestDatabase Database { get; private set; } = null!;

    public Seeded.TenantIds A { get; } = Seeded.Tenant("tenant-a");

    public Seeded.TenantIds B { get; } = Seeded.Tenant("tenant-b");

    /// <summary>Tenant A's customer with no contract, added here.</summary>
    public Guid CustomerWithoutContractA { get; } = Guid.NewGuid();

    /// <summary>Tenant B's customer with no contract, added here.</summary>
    public Guid CustomerWithoutContractB { get; } = Guid.NewGuid();

    /// <summary>The site of tenant A's second contract, added here.</summary>
    public Guid SecondContractSiteA { get; } = Guid.NewGuid();

    /// <summary>Tenant B's draft invoice, added here: no line, approval or correction names it.</summary>
    public Guid DraftB { get; } = Guid.NewGuid();

    /// <summary>Tenant B's seeded contract.</summary>
    public Guid ContractB { get; private set; }

    /// <summary>A seeded run of each tenant.</summary>
    public Guid RunA { get; private set; }

    public Guid RunB { get; private set; }

    /// <summary>A seeded invoice of tenant A.</summary>
    public Guid InvoiceA { get; private set; }

    public async ValueTask InitializeAsync()
    {
        var cancel = TestContext.Current.CancellationToken;
        Database = await TestDatabase.ChainSeededAsync(sql, "tenant_keys", cancel);
        try
        {
            await using (var readA = Database.NewContext(A.Id))
            {
                RunA = await readA.SettlementRuns.OrderBy(r => r.CreatedAtUtc).Select(r => r.Id).FirstAsync(cancel);
                InvoiceA = await readA.Invoices.OrderBy(i => i.Number).Select(i => i.Id).FirstAsync(cancel);
            }
            await using (var readB = Database.NewContext(B.Id))
            {
                ContractB = await readB.Contracts.Select(c => c.Id).SingleAsync(cancel);
                RunB = await readB.SettlementRuns.OrderBy(r => r.CreatedAtUtc).Select(r => r.Id).FirstAsync(cancel);
            }

            await using (var writeB = Database.NewContext(B.Id))
            {
                writeB.Customers.Add(new Customer
                {
                    Id = CustomerWithoutContractB,
                    TenantId = B.Id,
                    Code = "C90",
                    Name = "Buyer C90 (synthetic)",
                });
                writeB.Invoices.Add(new Invoice
                {
                    Id = DraftB,
                    TenantId = B.Id,
                    CustomerId = B.Customer,
                    SettlementRunId = RunB,
                    BillingMonth = new DateOnly(2026, 12, 1),
                    Number = "tenant-b-202612-C01-1",
                    CorrectsInvoiceId = null,
                    CreatedAtUtc = new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc),
                    TotalYen = 0m,
                });
                await writeB.SaveChangesAsync(cancel);
            }

            var secondCustomer = Guid.NewGuid();
            var secondContract = Guid.NewGuid();
            await using (var writeA = Database.NewContext(A.Id))
            {
                writeA.Customers.AddRange(
                    new Customer { Id = CustomerWithoutContractA, TenantId = A.Id, Code = "C90", Name = "Buyer C90 (synthetic)" },
                    new Customer { Id = secondCustomer, TenantId = A.Id, Code = "C02", Name = "Buyer C02 (synthetic)" });
                writeA.Contracts.Add(new Contract
                {
                    Id = secondContract,
                    TenantId = A.Id,
                    CustomerId = secondCustomer,
                    PlantId = A.Plant,
                    PpaUnitPriceYenPerKwh = 18.40m,
                    TopUpUnitPriceYenPerKwh = 24.85m,
                    TaxRatePercent = 10,
                    RemainderMode = RemainderMode.LargestRemainder,
                });
                writeA.Sites.Add(new Site
                {
                    Id = SecondContractSiteA,
                    TenantId = A.Id,
                    ContractId = secondContract,
                    Code = "S01",
                    Name = "Site S01 (synthetic)",
                });
                await writeA.SaveChangesAsync(cancel);
            }
        }
        catch
        {
            await Database.DisposeAsync();
            Database = null!;
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Database is not null)
        {
            await Database.DisposeAsync();
        }
    }
}
