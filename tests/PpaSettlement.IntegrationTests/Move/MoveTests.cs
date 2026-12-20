using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using PpaSettlement.Core;
using PpaSettlement.Data.Entities;
using PpaSettlement.Data.Seeding;
using PpaSettlement.IntegrationTests.Commands;
using PpaSettlement.IntegrationTests.Fixtures;
using PpaSettlement.Move;
using PpaSettlement.Testing;
using MoveJob = PpaSettlement.Move.Program;

namespace PpaSettlement.IntegrationTests.Move;

/// <summary>
/// The database move's copy job on two databases of the shared container, run through its console entry with its two
/// connection strings in its environment: it copies every table and compares them, exit 0; a table it skips, one value
/// changed, or a target table that stores a row differently, is found and rolled back, exit 1; a target that holds a row
/// or stands at another last migration is refused with nothing written, exit 2; a commit whose answer is lost is
/// verified by the comparison, exit 0; a failure after the commit, exit 4.
/// </summary>
[Trait("Kind", "integration")]
[Collection(SqlServerCollection.Name)]
public sealed class MoveTests(SqlServerFixture sql)
{
    private static readonly DateTime Interval = new(2026, 11, 10, 3, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// A source with a row in every table of the model, tenant B's designated-site contract and an invoice that
    /// corrects another among them, so both cycles of foreign keys are crossed: the copy exits 0, prints an equal
    /// comparison for each table, and the target's every table then holds the source's rows, count and checksum.
    /// </summary>
    [Fact]
    public async Task MoveCopiesEveryTableAndFindsThemEqual()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var source = await FullSourceAsync(cancel);
        await using var target = await TestDatabase.MigratedAsync(sql, "move_target", cancel);
        var sourceStates = await source.TableStatesAsync(cancel);
        Assert.All(sourceStates, t => Assert.True(t.Value.Rows > 0, $"{t.Key} holds no row in the source"));

        var (code, output, error) = await RunAsync(source, target, MoveOptions.None, cancel);

        Assert.True(code == MoveJob.Equal, $"exit {code}: {error}");
        foreach (var table in sourceStates.Keys)
        {
            Assert.Contains(output.Split('\n'), line => line.StartsWith($"compare: {table}: ", StringComparison.Ordinal)
                && line.TrimEnd().EndsWith(": equal", StringComparison.Ordinal));
        }
        Assert.Contains($"move: every table equal ({sourceStates.Count} tables", output, StringComparison.Ordinal);
        Assert.Equal(sourceStates, await target.TableStatesAsync(cancel));
    }

    /// <summary>
    /// The take-out: the copy leaves one table out, and the comparison names it, exit 1, the copy rolled back so the
    /// target holds no row.
    /// </summary>
    [Fact]
    public async Task MoveWithATableSkippedFindsItAndCommitsNothing()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var source = await FullSourceAsync(cancel);
        await using var target = await TestDatabase.MigratedAsync(sql, "move_skip", cancel);
        var options = new MoveOptions { Skip = new HashSet<string>(StringComparer.Ordinal) { "Approvals" } };

        var (code, output, error) = await RunAsync(source, target, options, cancel);

        Assert.Equal(MoveJob.Different, code);
        Assert.Contains("compare: Approvals: source 1 rows", output, StringComparison.Ordinal);
        Assert.Contains("move: Approvals differ; nothing committed", error, StringComparison.Ordinal);
        Assert.All(await target.TableStatesAsync(cancel), t => Assert.Equal(0, t.Value.Rows));
    }

    /// <summary>
    /// The forced failure: the target's Sites table has a column the model lacks, with a default, which the migration
    /// check does not read. Every row copies, but the stored rows differ, so the comparison names Sites, exit 1, and
    /// nothing is committed.
    /// </summary>
    [Fact]
    public async Task MoveFindsATargetTableThatStoresRowsDifferently()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var source = await FullSourceAsync(cancel);
        await using var target = await TestDatabase.MigratedAsync(sql, "move_differ", cancel);
        await using (var context = target.NewContext())
        {
            await context.Database.ExecuteSqlRawAsync(
                "ALTER TABLE [dbo].[Sites] ADD [Extra] int NOT NULL CONSTRAINT [DF_Sites_Extra] DEFAULT 1;", cancel);
        }

        var (code, output, error) = await RunAsync(source, target, MoveOptions.None, cancel);

        Assert.Equal(MoveJob.Different, code);
        Assert.Contains(output.Split('\n'), line => line.StartsWith("compare: Sites: ", StringComparison.Ordinal)
            && line.TrimEnd().EndsWith(": DIFFERENT", StringComparison.Ordinal));
        Assert.Contains("move: Sites differ; nothing committed", error, StringComparison.Ordinal);
        Assert.All(await target.TableStatesAsync(cancel), t => Assert.Equal(0, t.Value.Rows));
    }

    /// <summary>
    /// One value changed on the target inside the copy's transaction is found by the row hashes. The test's interceptor,
    /// as the copy's transaction starts, creates in it a trigger that adds 0.0001 yen to tenant B's contract price when
    /// the second pass sets that contract's designated site. The comparison names Contracts, exit 1, and the rollback
    /// takes the copy and the trigger with it.
    /// </summary>
    [Fact]
    public async Task MoveFindsOneValueChangedBeforeTheCommit()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var source = await FullSourceAsync(cancel);
        await using var target = await TestDatabase.MigratedAsync(sql, "move_value", cancel);
        var change = new OneValueChanged();
        var options = new MoveOptions { TargetInterceptors = [change] };

        var (code, output, error) = await RunAsync(source, target, options, cancel);

        Assert.Equal(1, change.Fired);
        Assert.Equal(MoveJob.Different, code);
        Assert.Contains(output.Split('\n'), line => line.StartsWith("compare: Contracts: ", StringComparison.Ordinal)
            && line.TrimEnd().EndsWith(": DIFFERENT", StringComparison.Ordinal));
        Assert.Contains("move: Contracts differ; nothing committed", error, StringComparison.Ordinal);
        Assert.All(await target.TableStatesAsync(cancel), t => Assert.Equal(0, t.Value.Rows));
        await using var context = target.NewContext();
        Assert.Equal(0, await context.Database
            .SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM sys.triggers")
            .SingleAsync(cancel));
    }

    /// <summary>
    /// The commit reaches the database but its answer is lost: a transient error (the paused database's 40613) right
    /// after it. The retry finds the target holding rows, compares them with the source instead of refusing, and exits
    /// 0 with every table equal.
    /// </summary>
    [Fact]
    public async Task MoveVerifiesACommitWhoseAnswerWasLost()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var source = await FullSourceAsync(cancel);
        await using var target = await TestDatabase.MigratedAsync(sql, "move_lost", cancel);
        var lost = new AfterCommit(() => throw WakeUpError.Create());
        var options = new MoveOptions { TargetInterceptors = [lost] };

        var (code, output, error) = await RunAsync(source, target, options, cancel);

        Assert.True(code == MoveJob.Equal, $"exit {code}: {error}");
        Assert.Equal(1, lost.Fired);
        Assert.Contains("move: every table equal", output, StringComparison.Ordinal);
        Assert.Equal(await source.TableStatesAsync(cancel), await target.TableStatesAsync(cancel));
    }

    /// <summary>
    /// The copy commits, then its check after the commit fails (the target does not open again): exit 4, the line
    /// saying the copy is committed and not checked, and the target holding the copy.
    /// </summary>
    [Fact]
    public async Task MoveReportsAFailureAfterTheCommit()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var source = await FullSourceAsync(cancel);
        await using var target = await TestDatabase.MigratedAsync(sql, "move_after", cancel);
        var fault = new DatabaseFault();
        var arm = new AfterCommit(() => fault.Arm(() => new InvalidOperationException("injected after the commit")));
        var options = new MoveOptions { TargetInterceptors = [arm, fault] };

        var (code, _, error) = await RunAsync(source, target, options, cancel);

        Assert.Equal(MoveJob.CommittedUnverified, code);
        Assert.Contains("move: failed after the commit: InvalidOperationException;", error, StringComparison.Ordinal);
        // Only the exception's type is printed, never its message, which can quote a value.
        Assert.DoesNotContain("injected after the commit", error, StringComparison.Ordinal);
        Assert.Contains("the copy is committed and not checked", error, StringComparison.Ordinal);
        Assert.Equal(await source.TableStatesAsync(cancel), await target.TableStatesAsync(cancel));
    }

    /// <summary>A target that already holds a row is refused, exit 2, its rows unchanged.</summary>
    [Fact]
    public async Task MoveRefusesATargetThatHoldsARow()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var source = await FullSourceAsync(cancel);
        await using var target = await TestDatabase.SeededAsync(sql, "move_full", cancel);
        var before = await target.TableStatesAsync(cancel);

        var (code, _, error) = await RunAsync(source, target, MoveOptions.None, cancel);

        Assert.Equal(MoveJob.Refused, code);
        Assert.Contains("move: refused: the target is not empty: ", error, StringComparison.Ordinal);
        Assert.Equal(before, await target.TableStatesAsync(cancel));
    }

    /// <summary>
    /// A target migrated to another last migration than the job's own is refused, exit 2, with nothing written: its
    /// tables stay empty and its history keeps the one extra row the test wrote.
    /// </summary>
    [Fact]
    public async Task MoveRefusesATargetAtAnotherMigration()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var source = await FullSourceAsync(cancel);
        await using var target = await TestDatabase.MigratedAsync(sql, "move_later", cancel);
        await using (var context = target.NewContext())
        {
            await context.Database.ExecuteSqlRawAsync(
                "INSERT INTO [dbo].[__EFMigrationsHistory] ([MigrationId], [ProductVersion]) VALUES (N'29991231000000_Later', N'10.0.15');",
                cancel);
        }

        var (code, _, error) = await RunAsync(source, target, MoveOptions.None, cancel);

        Assert.Equal(MoveJob.Refused, code);
        Assert.Contains("the target at 29991231000000_Later", error, StringComparison.Ordinal);
        Assert.All(await target.TableStatesAsync(cancel), t => Assert.Equal(0, t.Value.Rows));
        await using (var context = target.NewContext())
        {
            // The job's own migrations, and the one extra row.
            Assert.Equal(context.Database.GetMigrations().Count() + 1,
                (await context.Database.GetAppliedMigrationsAsync(cancel)).Count());
        }
    }

    /// <summary>
    /// An unset variable, and one database named twice, are refused before any connection, exit 2; the refusal names
    /// the variable, never a connection string.
    /// </summary>
    [Fact]
    public async Task MoveRefusesAnUnsetOrRepeatedDatabase()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.MigratedAsync(sql, "move_self", cancel);

        var unset = await RunAsync(new Dictionary<string, string>(), MoveOptions.None, cancel);
        Assert.Equal(MoveJob.Refused, unset.Code);
        Assert.Contains($"{MoveJob.SourceVariable} is not set", unset.Error, StringComparison.Ordinal);

        var same = await RunAsync(
            new Dictionary<string, string>
            {
                [MoveJob.SourceVariable] = database.ConnectionString,
                [MoveJob.TargetVariable] = database.ConnectionString,
            },
            MoveOptions.None,
            cancel);
        Assert.Equal(MoveJob.Refused, same.Code);
        Assert.Contains("name the same database", same.Error, StringComparison.Ordinal);
        Assert.DoesNotContain(database.ConnectionString, same.Output + same.Error, StringComparison.Ordinal);
    }

    /// <summary>
    /// The copy's order, read from the model: each table after the tables it names, but for the two keys that close a
    /// cycle, which the second pass sets; the contract's mode is written as LargestRemainder meanwhile, as the seed job
    /// writes it. A new cycle, or a new check constraint on a table in one, changes this list.
    /// </summary>
    [Fact]
    public async Task MovePlanBreaksEachCycleAtItsNullableKey()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.MigratedAsync(sql, "move_plan", cancel);
        await using var context = database.NewContext();

        var plan = CopyPlan.For(context);

        Assert.Equal(
            ["Contracts.RemainderSiteId", "Invoices.CorrectsInvoiceId"],
            plan.Tables.SelectMany(t => t.Deferred.Select(c => $"{t.Name}.{c}")).Order(StringComparer.Ordinal));
        var contracts = plan.Tables.Single(t => t.Name == "Contracts");
        Assert.Equal((int)RemainderMode.LargestRemainder, contracts.Substitutes[nameof(Contract.RemainderMode)]);
        var position = plan.Tables.Select((t, i) => (t.Name, i)).ToDictionary(p => p.Name, p => p.i);
        Assert.True(position["Tenants"] < position["Contracts"] && position["Contracts"] < position["Sites"]);
        Assert.True(position["Invoices"] < position["InvoiceLines"] && position["Sites"] < position["InvoiceLines"]);
        Assert.Equal(context.Model.GetEntityTypes().Count(), plan.Tables.Count);
    }

    /// <summary>
    /// Creates, the first time a transaction of its context starts, a trigger in that transaction: after an update of
    /// Contracts that leaves a contract in DesignatedSite mode, its PPA unit price gains 0.0001 yen.
    /// </summary>
    private sealed class OneValueChanged : DbTransactionInterceptor
    {
        private int _fired;

        public int Fired => Volatile.Read(ref _fired);

        public override async ValueTask<DbTransaction> TransactionStartedAsync(
            DbConnection connection, TransactionEndEventData eventData, DbTransaction result,
            CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _fired) == 1)
            {
                await using var command = connection.CreateCommand();
                command.Transaction = result;
                command.CommandText =
                    "CREATE TRIGGER [dbo].[TR_Contracts_OneValue] ON [dbo].[Contracts] AFTER UPDATE AS " +
                    "SET NOCOUNT ON; " +
                    "UPDATE c SET c.[PpaUnitPriceYenPerKwh] = c.[PpaUnitPriceYenPerKwh] + 0.0001 " +
                    "FROM [dbo].[Contracts] AS c JOIN inserted AS i ON i.[Id] = c.[Id] WHERE i.[RemainderMode] = 1;";
                await command.ExecuteNonQueryAsync(cancellationToken);
            }
            return result;
        }
    }

    /// <summary>Runs an action once, the first time a transaction of its context has committed.</summary>
    private sealed class AfterCommit(Action action) : DbTransactionInterceptor
    {
        private int _fired;

        public int Fired => Volatile.Read(ref _fired);

        public override Task TransactionCommittedAsync(
            DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _fired) == 1)
            {
                action();
            }
            return Task.CompletedTask;
        }
    }

    private Task<(int Code, string Output, string Error)> RunAsync(
        TestDatabase source, TestDatabase target, MoveOptions options, CancellationToken cancel) =>
        RunAsync(
            new Dictionary<string, string>
            {
                [MoveJob.SourceVariable] = source.ConnectionString,
                [MoveJob.TargetVariable] = target.ConnectionString,
            },
            options,
            cancel);

    private static async Task<(int Code, string Output, string Error)> RunAsync(
        Dictionary<string, string> environment, MoveOptions options, CancellationToken cancel)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = await MoveJob.RunAsync(
            name => environment.GetValueOrDefault(name), output, error, options, cancel);
        return (code, output.ToString(), error.ToString());
    }

    /// <summary>The seed's reference data, and one row in every other table, written as the source of a copy.</summary>
    private async Task<TestDatabase> FullSourceAsync(CancellationToken cancel)
    {
        var database = await TestDatabase.SeededAsync(sql, "move_source", cancel);
        var tenant = Seeded.Tenant("tenant-b");
        var month = ReferenceDataSeed.BillingMonth;
        var created = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        var run = new SettlementRun
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            CustomerId = tenant.Customer,
            BillingMonth = month,
            CreatedAtUtc = created,
            GenerationWh = 1_200,
            SurplusWh = 100,
        };
        var invoice = new Invoice
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            CustomerId = tenant.Customer,
            SettlementRunId = run.Id,
            BillingMonth = month,
            Number = $"{tenant.Key}-202611-C01-1",
            CreatedAtUtc = created,
            TotalYen = 22_088m,
        };
        var correction = new Invoice
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            CustomerId = tenant.Customer,
            SettlementRunId = run.Id,
            BillingMonth = month,
            Number = $"{tenant.Key}-202611-C01-2",
            CorrectsInvoiceId = invoice.Id,
            CreatedAtUtc = created.AddDays(1),
            TotalYen = 22_088m,
        };

        await using var context = database.NewContext();
        context.GenerationReadings.Add(new GenerationReading
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            PlantId = tenant.Plant,
            IntervalStartUtc = Interval,
            Version = 1,
            EnergyWh = 1_200,
        });
        context.ConsumptionReadings.Add(new ConsumptionReading
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            SiteId = tenant.Site,
            IntervalStartUtc = Interval,
            Version = 1,
            EnergyWh = 1_100,
        });
        context.SettlementRuns.Add(run);
        context.SettlementIntervals.Add(new SettlementInterval
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            SettlementRunId = run.Id,
            IntervalStartUtc = Interval,
            GenerationWh = 1_200,
            SurplusWh = 100,
        });
        context.Allocations.Add(new Allocation
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            SettlementRunId = run.Id,
            SiteId = tenant.Site,
            IntervalStartUtc = Interval,
            ConsumptionWh = 1_100,
            PpaWh = 1_100,
            TopUpWh = 0,
        });
        context.Invoices.AddRange(invoice, correction);
        context.InvoiceLines.Add(new InvoiceLine
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            InvoiceId = invoice.Id,
            SiteId = tenant.Site,
            Kind = LineKind.Ppa,
            Description = "PPA S01 (synthetic)",
            EnergyWh = 1_100,
            UnitPriceYenPerKwh = 18.40m,
            TaxRatePercent = 10,
            AmountYen = 20_240m,
        });
        context.InvoiceTaxLines.Add(new InvoiceTaxLine
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            InvoiceId = invoice.Id,
            TaxRatePercent = 10,
            TaxableAmountYen = 20_240m,
            TaxYen = 2_024m,
        });
        context.Approvals.Add(new Approval
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            InvoiceId = invoice.Id,
            ApprovedBy = "approver (synthetic)",
            ApprovedAtUtc = created,
        });
        await context.SaveChangesAsync(cancel);
        return database;
    }
}
