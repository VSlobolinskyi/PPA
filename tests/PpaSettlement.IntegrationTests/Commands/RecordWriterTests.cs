using System.Reflection;
using Microsoft.EntityFrameworkCore;
using PpaSettlement.Core.Time;
using PpaSettlement.Data.Commands;
using PpaSettlement.Data.Seeding;
using PpaSettlement.IntegrationTests.Fixtures;
using PpaSettlement.Testing;

namespace PpaSettlement.IntegrationTests.Commands;

[Trait("Kind", "integration")]
[Collection(SqlServerCollection.Name)]
public sealed class RecordWriterTests(SqlServerFixture sql)
{
    /// <summary>The writer of the reference data, as SPEC.md section 2 names it.</summary>
    public const string SeedJob = "the seed job";

    /// <summary>
    /// Rule R2: running a command changes only the records it is the writer of. Nothing here is a list: the tables come
    /// from the model, each record's writer from its <c>Writer:</c> line in SPEC.md section 2, and the commands from
    /// the code (every <see cref="ISettlementCommand"/> of the data project and of this test project, each naming its writer
    /// with <see cref="WriterAttribute"/>). On a seeded database, it runs each command under each tenant, whatever the
    /// command answers, then the seed job a second time, and after each compares every table: a table that changed
    /// is named with its record when the record's writer is not the one that ran. The commands run in the chain's
    /// order, the order in which SPEC.md section 2 lists each one's first record (readings, then the run, the invoice,
    /// the approval), each with an input built from the rows there just before it runs, so each one finds what the one
    /// before it wrote. The reading command writes the tenant's whole month, so the settlement command after it must
    /// succeed, and its run, intervals and allocations are compared as written; the invoicing command after it must
    /// succeed too, so its invoice, lines and tax lines are compared as written; and the approval command after it
    /// must issue that draft, so its approval is compared as written; each command's answer goes to the test's
    /// output. A <c>Writer:</c> line naming a writer the code does not have, a record of the model with no such
    /// line, and a command named as no record's writer fail too.
    /// </summary>
    [Fact]
    public async Task CommandsWriteOnlyTheirRecords()
    {
        var cancel = TestContext.Current.CancellationToken;
        var spec = SpecSection2.Read(RepositoryRoot.Find());
        var writers = spec.ToDictionary(r => r.Name, r => r.Writer, StringComparer.Ordinal);
        await using var database = await TestDatabase.SeededAsync(sql, "writers", cancel);
        var records = RecordsByTable(database);
        var commands = CommandTypes();
        var wrong = new List<string>();

        foreach (var record in records.Values.Where(r => !writers.ContainsKey(r)).Order(StringComparer.Ordinal))
        {
            wrong.Add($"{record}: a record of the model with no Writer: line in SPEC.md section 2");
        }
        var known = commands.Values.OfType<string>().Append(SeedJob).ToHashSet(StringComparer.Ordinal);
        foreach (var (record, writer) in writers.Where(w => !known.Contains(w.Value)).OrderBy(w => w.Key, StringComparer.Ordinal))
        {
            wrong.Add($"{record}: SPEC.md section 2 names its writer \"{writer}\", which is neither {SeedJob} nor a command of the code");
        }
        foreach (var (type, writer) in commands.OrderBy(c => c.Key.FullName, StringComparer.Ordinal))
        {
            if (writer is null)
            {
                wrong.Add($"{type.Name}: a command that names no writer ([Writer])");
            }
            else if (type.Assembly == typeof(ISettlementCommand).Assembly && !writers.ContainsValue(writer))
            {
                wrong.Add($"{type.Name}: names its writer \"{writer}\", which SPEC.md section 2 names for no record");
            }
        }

        // The chain's order: by the position of the first record SPEC.md section 2 names each command the writer of; a
        // command named for no record last; commands of one writer (a test-only one beside its writer's) by name.
        var firstRecord = spec.Select((record, position) => (record.Writer, position))
            .GroupBy(w => w.Writer, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Min(w => w.position), StringComparer.Ordinal);
        var chain = commands.Where(c => c.Value is not null)
            .OrderBy(c => firstRecord.GetValueOrDefault(c.Value!, int.MaxValue))
            .ThenBy(c => c.Key.FullName, StringComparer.Ordinal)
            .ToList();

        await using var host = new CommandHost(database);
        foreach (var tenant in new[] { Seeded.Tenant("tenant-a"), Seeded.Tenant("tenant-b") })
        {
            foreach (var (type, writer) in chain)
            {
                var command = await InputAsync(type, tenant, database, cancel);
                if (command is null)
                {
                    wrong.Add($"{type.Name}: no input this test can build; give it one in {nameof(InputAsync)}");
                    continue;
                }

                var before = await database.TableStatesAsync(cancel);
                string answer;
                var succeeded = false;
                try
                {
                    var result = await host.SendAsync(command, cancel);
                    succeeded = result.Error is null;
                    answer = result.ToString() ?? "";
                }
                catch (Exception e)
                {
                    answer = $"threw {e.GetType().Name}";
                }
                var after = await database.TableStatesAsync(cancel);
                TestContext.Current.TestOutputHelper?.WriteLine($"{type.Name} under {tenant.Key}: {answer}");
                // The settlement command runs on a complete month, so its writes are compared on a run that wrote them;
                // the invoicing command on that run, so the three invoice tables are compared after a draft that wrote
                // them; the approval command on that draft, so the approvals are compared after an approval it wrote.
                if (type == typeof(SettlementCommand) && !succeeded)
                {
                    wrong.Add($"{type.Name} under {tenant.Key}: expected to succeed on the month's readings, answered {answer}");
                }
                if (type == typeof(InvoicingCommand) && !succeeded)
                {
                    wrong.Add($"{type.Name} under {tenant.Key}: expected to succeed on the month's latest run, answered {answer}");
                }
                if (type == typeof(ApprovalCommand) && !succeeded)
                {
                    wrong.Add($"{type.Name} under {tenant.Key}: expected to issue the month's draft, answered {answer}");
                }
                Compare(before, after, writer!, $"{type.Name} under {tenant.Key} ({answer})", records, writers, wrong);
            }
        }

        var beforeSeed = await database.TableStatesAsync(cancel);
        await using (var context = database.NewContext())
        {
            await ReferenceDataSeed.RunAsync(context, cancel);
        }
        Compare(beforeSeed, await database.TableStatesAsync(cancel), SeedJob, "the seed job's second run", records, writers, wrong);

        Assert.True(wrong.Count == 0,
            "Rule R2, one writer per record:" + Environment.NewLine + string.Join(Environment.NewLine, wrong));
    }

    /// <summary>Each table that changed between the two states, whose record's writer is not <paramref name="writer"/>.</summary>
    private static void Compare(
        Dictionary<string, TableState> before, Dictionary<string, TableState> after, string writer, string ran,
        Dictionary<string, string> records, Dictionary<string, string> writers, List<string> wrong)
    {
        foreach (var table in after.Keys.Order(StringComparer.Ordinal))
        {
            if (before.TryGetValue(table, out var was) && was == after[table])
            {
                continue;
            }
            var record = records[table];
            var owner = writers.GetValueOrDefault(record);
            if (owner != writer)
            {
                wrong.Add($"{table}: changed by {ran}, whose writer is \"{writer}\"; SPEC.md section 2 names "
                    + $"{record}'s writer \"{owner ?? "(none)"}\" ({was} before, {after[table]} after)");
            }
        }
    }

    /// <summary>Each table of the model, with the record (the entity's name) it holds.</summary>
    private static Dictionary<string, string> RecordsByTable(TestDatabase database)
    {
        using var context = database.NewContext();
        return context.Model.GetEntityTypes()
            .Where(e => e.GetTableName() is not null)
            .ToDictionary(e => e.GetTableName()!, e => e.ClrType.Name, StringComparer.Ordinal);
    }

    /// <summary>
    /// Every command of the code, with the writer it names: the four of the data project and this project's test-only
    /// ones, which run through the same pipeline.
    /// </summary>
    private static Dictionary<Type, string?> CommandTypes() =>
        new[] { typeof(ISettlementCommand).Assembly, typeof(RecordWriterTests).Assembly }
            .SelectMany(a => a.GetTypes())
            .Where(t => t.IsClass && !t.IsAbstract && typeof(ISettlementCommand).IsAssignableFrom(t))
            .ToDictionary(t => t, t => t.GetCustomAttribute<WriterAttribute>()?.Name);

    /// <summary>
    /// The input a command runs with under <paramref name="tenant"/>, from the rows there when it is called, just before
    /// the command runs. A command this method does not know gets one when its first parameter is the tenant and every
    /// other one has a default.
    /// </summary>
    private static async Task<ISettlementCommand?> InputAsync(
        Type type, Seeded.TenantIds tenant, TestDatabase database, CancellationToken cancel)
    {
        var month = ReferenceDataSeed.BillingMonth;
        await using var context = database.NewContext(tenant.Id);
        if (type == typeof(ReadingCommand))
        {
            // A complete month: the plant and every site, in every half-hour, so the settlement command after it succeeds.
            var sites = await context.Sites.Select(s => s.Id).ToListAsync(cancel);
            return new ReadingCommand(tenant.Id,
            [
                .. BillingMonth.FromFirstDay(month).HalfHours().SelectMany(start => sites
                    .Select(site => new ReadingValue(ReadingSource.Site, site, start, 400))
                    .Prepend(new ReadingValue(ReadingSource.Plant, tenant.Plant, start, 1_000))),
            ]);
        }
        if (type == typeof(SettlementCommand))
        {
            return new SettlementCommand(tenant.Id, tenant.Customer, month);
        }
        // The invoicing command takes the month's latest run, and the approval command the month's latest invoice, as
        // the settlement and invoicing commands just before them in the chain wrote them. The invoicing command runs on
        // the run the settlement command wrote and writes the month's draft, so the three invoice tables are compared
        // after a draft that wrote them. The approval command runs on that draft and issues it, writing its Approval
        // and nothing else, which the comparison after it checks.
        if (type == typeof(InvoicingCommand))
        {
            var run = await context.SettlementRuns
                .Where(r => r.CustomerId == tenant.Customer && r.BillingMonth == month)
                .OrderByDescending(r => r.CreatedAtUtc).Select(r => r.Id).FirstOrDefaultAsync(cancel);
            return new InvoicingCommand(tenant.Id, run == Guid.Empty ? Guid.NewGuid() : run);
        }
        if (type == typeof(ApprovalCommand))
        {
            var invoice = await context.Invoices
                .Where(i => i.CustomerId == tenant.Customer && i.BillingMonth == month)
                .OrderByDescending(i => i.CreatedAtUtc).Select(i => i.Id).FirstOrDefaultAsync(cancel);
            return new ApprovalCommand(tenant.Id, invoice == Guid.Empty ? Guid.NewGuid() : invoice, "Sample Approver (synthetic)");
        }

        var constructor = type.GetConstructors().FirstOrDefault(c => c.GetParameters() is [{ } first, ..] parameters
            && first.ParameterType == typeof(Guid)
            && parameters.Skip(1).All(p => p.HasDefaultValue));
        return constructor?.Invoke([tenant.Id, .. constructor.GetParameters().Skip(1).Select(p => p.DefaultValue)]) as ISettlementCommand;
    }
}
