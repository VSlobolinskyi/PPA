using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using PpaSettlement.Core;
using PpaSettlement.Data.Commands;
using PpaSettlement.Data.Entities;
using PpaSettlement.Data.Resilience;
using PpaSettlement.Data.Seeding;
using PpaSettlement.IntegrationTests.Fixtures;
using PpaSettlement.Testing;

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
    /// ratios and, here, no reading). The approval command, given its own tenant's invoice, finds it and issues it:
    /// sent after every other case, it succeeds and writes one <c>Approvals</c> row and nothing else, so a lookup that
    /// finds nothing at all would fail here. The reading command, given its own
    /// tenant's plant and sites, writes; that case is <c>ReadingCommandTests.FirstReadingIsVersionOne</c>. So does the
    /// invoicing command, given its own tenant's run: it would replace this test's own draft, so that case is
    /// <c>InvoicingCommandTests.InvoiceFromRunMatchesItsAllocations</c>.
    /// </summary>
    [Fact]
    public async Task UnknownIdIsNotFound()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "notfound", cancel);
        var a = Seeded.Tenant("tenant-a");
        var b = Seeded.Tenant("tenant-b");
        // This test's database holds the reference data alone, the settlement command writes a run only from a month
        // of readings, and the invoicing command an invoice only from a run, so each tenant gets one of each here,
        // written directly as this test's own data, for the invoicing and approval commands to look up.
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

        var issued = await host.SendAsync(new ApprovalCommand(a.Id, invoiceA, "Approver"), cancel);
        Assert.True(issued.Succeeded, issued.ToString());
        var after = await database.TableStatesAsync(cancel);
        Assert.True(before.Remove("Approvals", out var approvalsBefore));
        Assert.True(after.Remove("Approvals", out var approvalsAfter));
        Assert.Equal(approvalsBefore.Rows + 1, approvalsAfter.Rows);
        Assert.Equal(before, after);
    }

    /// <summary>
    /// SPEC.md section 2: a command whose write loses a unique key to another command's write committed meanwhile
    /// fails with <c>ConcurrentWrite</c>, naming the record, and writes nothing. The other writer's row is written here
    /// before the command runs, and the test-only command carries its key as input: what is under test is the frame's
    /// answer to the database's error, not the timing of two commands (the reading command's own race is
    /// <c>ReadingCommandTests.ReadingVersionRaceWritesNothing</c>). The command saves, in one batch, nine
    /// ConsumptionReadings and then the GenerationReading whose key is taken, so the save's first entry is not the
    /// conflicting row: the answer names <c>GenerationReading</c>, the record of the index the error names, and not
    /// <c>ConsumptionReading</c>. A lost unique key is not among EF Core's transient errors, so even a retrying host
    /// starts one transaction. The message names neither the tenant nor the plant.
    /// </summary>
    [Fact]
    public async Task UniqueKeyLostAnswersConcurrentWrite()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "lostkey", cancel);
        var a = Seeded.Tenant("tenant-a");
        await using (var other = database.NewContext(a.Id))
        {
            other.GenerationReadings.Add(new GenerationReading
            {
                Id = Guid.NewGuid(),
                TenantId = a.Id,
                PlantId = a.Plant,
                IntervalStartUtc = TestOnlyCommandHandlers.TakenInterval,
                Version = 1,
                EnergyWh = 999,
            });
            await other.SaveChangesAsync(cancel);
        }
        await using var host = new CommandHost(database, Quick);
        var before = await database.TableStatesAsync(cancel);

        var result = await host.SendAsync(new WritesATakenKey(a.Id, Version: 1), cancel);

        Assert.Equal((CommandErrorCode?)CommandErrorCode.ConcurrentWrite, result.Error?.Code);
        var message = result.Error!.Message;
        // The whole message on failure, so a wrong record named is read in full.
        Assert.True(message.Contains($"a unique key of the {nameof(GenerationReading)} record", StringComparison.Ordinal), message);
        Assert.False(message.Contains(nameof(ConsumptionReading), StringComparison.Ordinal), message);
        Assert.DoesNotContain(a.Id.ToString(), message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(a.Plant.ToString(), message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, host.TransactionsStarted);
        Assert.Equal(before, await database.TableStatesAsync(cancel));
    }

    /// <summary>
    /// SPEC.md section 2: a deadlock's victim that is not run again "fails with <c>ConcurrentWrite</c> and writes
    /// nothing, never with the database's own error". A test-only command's insert meets SQL Server's error 1205,
    /// injected before the database is reached, in every attempt (the fault lets each attempt's first three commands
    /// through: the tenant check, the plant's lookup and the version's). On a host that does not retry (EF Core's own
    /// strategy, which wraps a transient error it does not retry in an <c>InvalidOperationException</c>) the command
    /// answers at once, one transaction started; on a retrying host (three retries, 50 ms apart) it answers once its
    /// retries are spent, after the policy's <c>MaxRetryCount</c> + 1 transactions. Each attempt reached its insert,
    /// and nothing was written; the message holds none of the database's text.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeadlockNotRetriedAnswersConcurrentWrite(bool retrying)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "deadlock", cancel);
        var tenant = Seeded.Tenant("tenant-a").Id;
        var commands = new GenerationReadingInserts();
        var fault = new DatabaseFault();
        void ArmForTheNextInsert() => fault.Arm(() => SqlErrors.Create(1205, 13, WakeUpError.Server, Deadlock),
            count: 1, point: FaultPoint.Command, skip: 3);
        ArmForTheNextInsert();
        fault.OnInjected = ArmForTheNextInsert;
        var retry = retrying ? Quick : null;
        await using var host = new CommandHost(database, retry, commands, fault);
        var before = await database.TableStatesAsync(cancel);

        var result = await host.SendAsync(new WritesWhenValid(tenant, EnergyWh: 5), cancel);

        Assert.True(result.Error?.Code == CommandErrorCode.ConcurrentWrite, result.ToString());
        var message = result.Error!.Message;
        Assert.DoesNotContain("deadlocked on lock resources", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Rerun the transaction", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(WakeUpError.Server, message, StringComparison.OrdinalIgnoreCase);
        var attempts = retry is null ? 1 : retry.MaxRetryCount + 1;
        Assert.Equal(attempts, host.TransactionsStarted);
        Assert.Equal(attempts, fault.Injected);
        Assert.Equal(attempts, commands.Inserts);
        Assert.Equal(before, await database.TableStatesAsync(cancel));
    }

    /// <summary>
    /// The isolation level each command's transaction runs at, as the server reports it from inside the transaction:
    /// SNAPSHOT (5) for the settlement and invoicing commands, which declare that they read one consistent view, and
    /// READ COMMITTED (2) for the reading command, which does not. The invoicing command is given a run of no record
    /// and answers <c>NotFound</c>; its transaction has begun all the same. Then the settlement and reading commands on
    /// one context whose connection the test keeps open, so that both run on one session: the reading sent after the
    /// settlement still runs at READ COMMITTED.
    /// </summary>
    [Fact]
    public async Task CommandsRunAtTheirIsolationLevel()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "isolation", cancel);
        var a = Seeded.Tenant("tenant-a");
        var probe = new IsolationProbe();
        await using var host = new CommandHost(database, null, probe);

        var reading = await host.SendAsync(new ReadingCommand(a.Id, [new(ReadingSource.Plant, a.Plant, Interval, 1)]), cancel);
        Assert.True(reading.Succeeded, reading.ToString());
        // Tenant A's month holds only the one reading above, so the run is refused for its missing readings; its
        // transaction has run all the same.
        var settlement = await host.SendAsync(new SettlementCommand(a.Id, a.Customer, Month), cancel);
        Assert.Equal((CommandErrorCode?)CommandErrorCode.MissingReadings, settlement.Error?.Code);
        var invoicing = await host.SendAsync(new InvoicingCommand(a.Id, Guid.NewGuid()), cancel);
        Assert.Equal((CommandErrorCode?)CommandErrorCode.NotFound, invoicing.Error?.Code);

        Assert.Equal([ReadCommitted, Snapshot, Snapshot], probe.Levels);

        var kept = new IsolationProbe();
        await using var keptHost = new CommandHost(database, null, kept);
        await keptHost.InScopeAsync(async (context, mediator) =>
        {
            await context.Database.OpenConnectionAsync(cancel);
            var run = await mediator.Send(new SettlementCommand(a.Id, a.Customer, Month), cancel);
            Assert.Equal((CommandErrorCode?)CommandErrorCode.MissingReadings, run.Error?.Code);
            var next = await mediator.Send(new ReadingCommand(a.Id, [new(ReadingSource.Plant, a.Plant, Interval, 2)]), cancel);
            Assert.True(next.Succeeded, next.ToString());
        });
        Assert.Equal([Snapshot, ReadCommitted], kept.Levels);
    }

    /// <summary>sys.dm_exec_sessions' <c>transaction_isolation_level</c> for READ COMMITTED.</summary>
    private const short ReadCommitted = 2;

    /// <summary>sys.dm_exec_sessions' <c>transaction_isolation_level</c> for SNAPSHOT.</summary>
    private const short Snapshot = 5;

    /// <summary>The text SQL Server gives a deadlock's victim (error 1205).</summary>
    private const string Deadlock =
        "Transaction (Process ID 64) was deadlocked on lock resources with another process and has been chosen as the deadlock victim. Rerun the transaction.";

    /// <summary>Three retries, 50 ms apart, well inside a 30-second budget.</summary>
    private static readonly RetryPolicy Quick = new(
        Budget: TimeSpan.FromSeconds(30),
        ConnectCap: TimeSpan.FromSeconds(8),
        Delays: [TimeSpan.FromMilliseconds(50)],
        MaxRetryCount: 3,
        MinimumAttempt: TimeSpan.FromMilliseconds(100));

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
        // A line and its rate's tax line, which the approval asks of a draft (rule I2).
        context.InvoiceLines.Add(new InvoiceLine
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            InvoiceId = invoice.Id,
            SiteId = tenant.Site,
            Kind = LineKind.Ppa,
            Description = "Electricity (synthetic)",
            TaxRatePercent = 10,
        });
        context.InvoiceTaxLines.Add(new InvoiceTaxLine
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            InvoiceId = invoice.Id,
            TaxRatePercent = 10,
        });
        await context.SaveChangesAsync(cancel);
        return (run.Id, invoice.Id);
    }
}

/// <summary>Counts the inserts into GenerationReadings a host's contexts send, before any later interceptor runs.</summary>
internal sealed class GenerationReadingInserts : DbCommandInterceptor
{
    private int _inserts;

    public int Inserts => Volatile.Read(ref _inserts);

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        Count(command);
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Count(command);
        return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
    }

    private void Count(DbCommand command)
    {
        if (command.CommandText.Contains("INSERT INTO [GenerationReadings]", StringComparison.Ordinal))
        {
            Interlocked.Increment(ref _inserts);
        }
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
