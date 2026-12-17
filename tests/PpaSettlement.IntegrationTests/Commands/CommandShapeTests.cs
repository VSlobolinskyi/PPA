using PpaSettlement.Data;
using PpaSettlement.Data.Commands;

namespace PpaSettlement.IntegrationTests.Commands;

[Trait("Kind", "integration")]
[Collection(SqlServerCollection.Name)]
public sealed class CommandShapeTests(SqlServerFixture sql)
{
    private static readonly DateTime Interval = new(2026, 11, 10, 3, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// SPEC.md section 2: a command runs in one database transaction and either succeeds or fails with a typed error
    /// and writes nothing. Test-only commands that save a row and then return a typed error, or throw, leave every
    /// table as it was, and the exception reaches the caller; one whose input fails its validator answers
    /// <c>InvalidInput</c> naming the field and writes nothing. The same command with valid input writes its row, so
    /// the rows above were written and then rolled back.
    /// </summary>
    [Fact]
    public async Task CommandsRollBackOnError()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "rollback", cancel);
        await using var host = new CommandHost(database);
        var tenant = Seeded.Tenant("tenant-a").Id;
        var before = await database.TableStatesAsync(cancel);

        var failed = await host.SendAsync(new WritesThenFails(tenant), cancel);
        Assert.Equal((CommandErrorCode?)CommandErrorCode.MissingReadings, failed.Error?.Code);
        Assert.Equal(before, await database.TableStatesAsync(cancel));

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => host.SendAsync(new WritesThenThrows(tenant), cancel));
        Assert.Equal(TestOnlyCommandHandlers.Failure, thrown.Message);
        Assert.Equal(before, await database.TableStatesAsync(cancel));

        // The rollback after this one fails (its transaction is gone with the connection); the handler's own
        // exception is still the one that reaches the caller.
        var lost = await Record.ExceptionAsync(() => host.SendAsync(new WritesThenLosesTheConnection(tenant), cancel));
        Assert.IsType<ConnectionLost>(lost);
        Assert.Equal(before, await database.TableStatesAsync(cancel));

        var invalid = await host.SendAsync(new WritesWhenValid(tenant, EnergyWh: -1), cancel);
        Assert.Equal((CommandErrorCode?)CommandErrorCode.InvalidInput, invalid.Error?.Code);
        // Ignoring case: FluentValidation's property-name resolver is process-wide, and the API's host, which other
        // tests in this process start, sets it to camel case.
        Assert.Contains(nameof(WritesWhenValid.EnergyWh), invalid.Error!.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(before, await database.TableStatesAsync(cancel));

        var written = await host.SendAsync(new WritesWhenValid(tenant, EnergyWh: 5), cancel);
        Assert.True(written.Succeeded, written.ToString());
        var after = await database.TableStatesAsync(cancel);
        Assert.Equal(before["GenerationReadings"].Rows + 1, after["GenerationReadings"].Rows);
    }

    /// <summary>
    /// SPEC.md section 2: a validator's failure is <c>InvalidInput</c>, decided before anything else, so no database
    /// transaction starts and nothing is written. Among the inputs: a null reading in a reading command's values, and a
    /// settlement command with no billing month (<c>default(DateOnly)</c>). The same host then starts one transaction
    /// for a valid command, so the count is read.
    /// </summary>
    [Fact]
    public async Task InvalidInputStartsNoTransaction()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "invalid", cancel);
        await using var host = new CommandHost(database);
        var a = Seeded.Tenant("tenant-a");
        var before = await database.TableStatesAsync(cancel);

        var invalid = new List<(string Case, ISettlementCommand Command)>
        {
            ("a null reading", new ReadingCommand(a.Id, [null!])),
            ("a reading off the half-hour", new ReadingCommand(a.Id, [new(ReadingSource.Plant, a.Plant, Interval.AddMinutes(10), 1)])),
            ("a reading command with an empty write key", new ReadingCommand(a.Id, [new(ReadingSource.Plant, a.Plant, Interval, 1)]) { WriteKey = Guid.Empty }),
            ("a settlement command with an empty write key", new SettlementCommand(a.Id, a.Customer, Month) { WriteKey = Guid.Empty }),
            ("no billing month", new SettlementCommand(a.Id, a.Customer, default)),
            ("a billing month not on day 1", new SettlementCommand(a.Id, a.Customer, Month.AddDays(1))),
            ("no tenant id", new SettlementCommand(Guid.Empty, a.Customer, Month)),
            ("a test-only command's own rule", new WritesWhenValid(a.Id, EnergyWh: -1)),
        };
        var wrong = new List<string>();
        foreach (var (name, command) in invalid)
        {
            var error = (await host.SendAsync(command, cancel)).Error;
            if (error?.Code != CommandErrorCode.InvalidInput)
            {
                wrong.Add($"{name}: expected InvalidInput, got {error?.ToString() ?? "success"}");
            }
        }

        Assert.True(wrong.Count == 0, "Commands that answered otherwise:" + Environment.NewLine + string.Join(Environment.NewLine, wrong));
        Assert.Equal(0, host.TransactionsStarted);
        Assert.Equal(before, await database.TableStatesAsync(cancel));

        Assert.True((await host.SendAsync(new WritesWhenValid(a.Id), cancel)).Succeeded);
        Assert.Equal(1, host.TransactionsStarted);
    }

    /// <summary>
    /// Rule T1: a command never changes the tenant of the context it runs on. On a context already scoped to tenant A,
    /// a command for tenant B is refused before it runs, writing nothing, and the context stays tenant A's; a command
    /// for tenant A runs, and the context is tenant A's after it. On a context with no tenant, a command leaves it with
    /// none.
    /// </summary>
    [Fact]
    public async Task CommandKeepsTheContextsTenant()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "keeptenant", cancel);
        await using var host = new CommandHost(database);
        var a = Seeded.Tenant("tenant-a");
        var b = Seeded.Tenant("tenant-b");
        var before = await database.TableStatesAsync(cancel);

        await host.InScopeAsync(async (context, mediator) =>
        {
            context.CurrentTenantId = a.Id;
            var refused = await Record.ExceptionAsync(() => mediator.Send(new WritesWhenValid(b.Id, EnergyWh: 5), cancel));
            Assert.IsType<InvalidOperationException>(refused);
            Assert.DoesNotContain(a.Id.ToString(), refused.Message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(b.Id.ToString(), refused.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(a.Id, context.CurrentTenantId);
            Assert.Equal(before, await database.TableStatesAsync(cancel));

            Assert.True((await mediator.Send(new WritesWhenValid(a.Id, EnergyWh: 5), cancel)).Succeeded);
            Assert.Equal(a.Id, context.CurrentTenantId);
        });

        await host.InScopeAsync(async (context, mediator) =>
        {
            Assert.True((await mediator.Send(new WritesWhenValid(b.Id, EnergyWh: 5), cancel)).Succeeded);
            Assert.Null(context.CurrentTenantId);
        });

        var after = await database.TableStatesAsync(cancel);
        Assert.Equal(before["GenerationReadings"].Rows + 2, after["GenerationReadings"].Rows);
    }

    /// <summary>
    /// SPEC.md section 2 and rule T2: each command, given an id of no record, or the other tenant's id, fails
    /// <c>NotFound</c> naming the id's record, and given a tenant id of no tenant, <c>NotFound</c> naming
    /// <c>Tenant</c>; none writes a row, every table compared after all of them. Given its own tenant's ids, the
    /// settlement command finds the customer and goes on to <c>MissingReadings</c> (tenant A's November has no fixed
    /// ratios and, here, no reading), and the invoicing and approval commands find theirs and go on to
    /// <c>NotYetBuilt</c>, so a lookup that finds nothing at all would fail here. The reading command, given its own
    /// tenant's plant and sites, writes; that case is <c>ReadingCommandTests.FirstReadingIsVersionOne</c>.
    /// </summary>
    [Fact]
    public async Task UnknownIdIsNotFound()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "notfound", cancel);
        var a = Seeded.Tenant("tenant-a");
        var b = Seeded.Tenant("tenant-b");
        // The seed job writes no run or invoice, no command writes an invoice yet, and the settlement command writes a
        // run only from a month of readings, so each tenant gets one of each here, written directly as this test's own
        // data, for the invoicing and approval commands to look up.
        var (runA, invoiceA) = await AddRunAndInvoiceAsync(database, a, cancel);
        var (runB, invoiceB) = await AddRunAndInvoiceAsync(database, b, cancel);
        await using var host = new CommandHost(database);
        var before = await database.TableStatesAsync(cancel);

        var none = Guid.NewGuid();
        var noTenant = Guid.NewGuid();
        var expected = new List<(string Case, ISettlementCommand Command, CommandErrorCode Code, string? Message)>
        {
            ("a plant of no record", Reading(a.Id, ReadingSource.Plant, none), CommandErrorCode.NotFound, NotFound(nameof(Plant), none)),
            ("a site of no record", Reading(a.Id, ReadingSource.Site, none), CommandErrorCode.NotFound, NotFound(nameof(Site), none)),
            ("tenant B's plant", Reading(a.Id, ReadingSource.Plant, b.Plant), CommandErrorCode.NotFound, NotFound(nameof(Plant), b.Plant)),
            ("tenant B's site", Reading(a.Id, ReadingSource.Site, b.Site), CommandErrorCode.NotFound, NotFound(nameof(Site), b.Site)),
            ("a customer of no record", new SettlementCommand(a.Id, none, Month), CommandErrorCode.NotFound, NotFound(nameof(Customer), none)),
            ("tenant B's customer", new SettlementCommand(a.Id, b.Customer, Month), CommandErrorCode.NotFound, NotFound(nameof(Customer), b.Customer)),
            ("a run of no record", new InvoicingCommand(a.Id, none), CommandErrorCode.NotFound, NotFound(nameof(SettlementRun), none)),
            ("tenant B's run", new InvoicingCommand(a.Id, runB), CommandErrorCode.NotFound, NotFound(nameof(SettlementRun), runB)),
            ("an invoice of no record", new ApprovalCommand(a.Id, none, "Approver"), CommandErrorCode.NotFound, NotFound(nameof(Invoice), none)),
            ("tenant B's invoice", new ApprovalCommand(a.Id, invoiceB, "Approver"), CommandErrorCode.NotFound, NotFound(nameof(Invoice), invoiceB)),

            ("reading, no tenant", Reading(noTenant, ReadingSource.Plant, a.Plant), CommandErrorCode.NotFound, NotFound(nameof(Tenant), noTenant)),
            ("settlement, no tenant", new SettlementCommand(noTenant, a.Customer, Month), CommandErrorCode.NotFound, NotFound(nameof(Tenant), noTenant)),
            ("invoicing, no tenant", new InvoicingCommand(noTenant, runA), CommandErrorCode.NotFound, NotFound(nameof(Tenant), noTenant)),
            ("approval, no tenant", new ApprovalCommand(noTenant, invoiceA, "Approver"), CommandErrorCode.NotFound, NotFound(nameof(Tenant), noTenant)),

            ("settlement, tenant A's customer", new SettlementCommand(a.Id, a.Customer, Month), CommandErrorCode.MissingReadings, null),
            ("invoicing, tenant A's run", new InvoicingCommand(a.Id, runA), CommandErrorCode.NotYetBuilt, null),
            ("approval, tenant A's invoice", new ApprovalCommand(a.Id, invoiceA, "Approver"), CommandErrorCode.NotYetBuilt, null),
        };

        var wrong = new List<string>();
        foreach (var (name, command, code, message) in expected)
        {
            var error = (await host.SendAsync(command, cancel)).Error;
            if (error?.Code != code || (message is not null && error.Message != message))
            {
                wrong.Add($"{name}: expected {code}{(message is null ? "" : $" \"{message}\"")}, got {error?.ToString() ?? "success"}");
            }
        }

        Assert.True(wrong.Count == 0, "Commands that answered otherwise:" + Environment.NewLine + string.Join(Environment.NewLine, wrong));
        Assert.Equal(before, await database.TableStatesAsync(cancel));
    }

    private static readonly DateOnly Month = ReferenceDataSeed.BillingMonth;

    private static ReadingCommand Reading(Guid tenant, ReadingSource source, Guid id) =>
        new(tenant, [new ReadingValue(source, id, Interval, 1)]);

    private static string NotFound(string record, Guid id) => CommandError.NotFound(record, id).Message;

    private static async Task<(Guid Run, Guid Invoice)> AddRunAndInvoiceAsync(
        TestDatabase database, Seeded.TenantIds tenant, CancellationToken cancel)
    {
        var run = new SettlementRun
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            CustomerId = tenant.Customer,
            BillingMonth = Month,
            CreatedAtUtc = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc),
        };
        var invoice = new Invoice
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            CustomerId = tenant.Customer,
            SettlementRunId = run.Id,
            BillingMonth = Month,
            Number = $"{tenant.Key}-202611-C01-1",
            CreatedAtUtc = run.CreatedAtUtc,
        };
        await using var context = database.NewContext();
        context.SettlementRuns.Add(run);
        await context.SaveChangesAsync(cancel);
        context.Invoices.Add(invoice);
        await context.SaveChangesAsync(cancel);
        return (run.Id, invoice.Id);
    }
}

/// <summary>The ids the seed job writes, read from its own data, which has fixed ids.</summary>
public static class Seeded
{
    /// <summary>A tenant's id and key, and the ids of its customer, its plant and its first site.</summary>
    public sealed record TenantIds(Guid Id, string Key, Guid Customer, Guid Plant, Guid Site);

    public static TenantIds Tenant(string key)
    {
        var data = ReferenceDataSeed.Build();
        var tenant = data.Tenants.Single(t => t.Key == key);
        return new TenantIds(
            tenant.Id,
            tenant.Key,
            data.Customers.Single(c => c.TenantId == tenant.Id).Id,
            data.Plants.Single(p => p.TenantId == tenant.Id).Id,
            data.Sites.Where(s => s.TenantId == tenant.Id).OrderBy(s => s.Code, StringComparer.Ordinal).First().Id);
    }
}
