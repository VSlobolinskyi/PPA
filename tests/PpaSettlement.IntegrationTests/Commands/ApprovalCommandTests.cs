using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using PpaSettlement.Data.Commands;
using PpaSettlement.Data.Entities;
using PpaSettlement.Data.Resilience;
using PpaSettlement.IntegrationTests.Fixtures;
using static PpaSettlement.IntegrationTests.Commands.MonthOfReadings;

namespace PpaSettlement.IntegrationTests.Commands;

/// <summary>
/// The approval command on a seeded database (SPEC.md section 2, <c>Approval</c>, the Approval row and the commands
/// paragraph; rules I2, I3, I5, T2): a draft written, settled and invoiced through the commands, then issued once with
/// who and when; a second approval, a stale or tied run, an empty item and a retry after a lost commit answer; two
/// approvals at once, an approval racing the draft's rebuild, and an approval that holds no other tenant's command.
/// </summary>
[Trait("Kind", "integration")]
[Collection(SqlServerCollection.Name)]
public sealed class ApprovalCommandTests(SqlServerFixture sql)
{
    /// <summary>Three retries, 50 ms apart, well inside a 30-second budget.</summary>
    private static readonly RetryPolicy Quick = new(
        Budget: TimeSpan.FromSeconds(30),
        ConnectCap: TimeSpan.FromSeconds(8),
        Delays: [TimeSpan.FromMilliseconds(50)],
        MaxRetryCount: 3,
        MinimumAttempt: TimeSpan.FromMilliseconds(100));

    /// <summary>How long a command is held for another to complete, or to reach the point it is held at.</summary>
    private static readonly TimeSpan PollTimeout = TimeSpan.FromSeconds(20);

    /// <summary>The approver's name the tests give, synthetic.</summary>
    private const string Approver = "Approver A (synthetic)";

    /// <summary>
    /// The approval command's query for the invoice's approval, its third check: of its two queries on
    /// <c>Approvals</c>, the one by <c>InvoiceId</c>.
    /// </summary>
    private static bool IsApprovalCheckQuery(DbCommand command) =>
        command.CommandText.Contains("FROM [Approvals]", StringComparison.Ordinal)
        && command.CommandText.Contains("[InvoiceId] =", StringComparison.Ordinal);

    /// <summary>The query for the month's runs, the last read before the approval's insert (and the invoicing's own).</summary>
    private static bool IsMonthsRunsQuery(DbCommand command) =>
        command.CommandText.Contains("FROM [SettlementRuns]", StringComparison.Ordinal)
        && command.CommandText.Contains("SELECT [s].[Id], [s].[CreatedAtUtc]", StringComparison.Ordinal);

    /// <summary>The invoicing command's query for the month's invoices, the one that finds the month's draft.</summary>
    private static bool IsDraftQuery(DbCommand command) =>
        command.CommandText.Contains("FROM [Invoices]", StringComparison.Ordinal)
        && command.CommandText.Contains("[Approvals]", StringComparison.Ordinal);

    /// <summary>
    /// Rule I3: "writes one <c>Approval</c> with the current UTC time". Tenant A's November written, settled and
    /// invoiced through the commands; the approval with the name <c>Approver A (synthetic)</c> succeeds and returns its
    /// write key, and the one <c>Approvals</c> row has that id, the invoice, the name, and an <c>ApprovedAtUtc</c>, in
    /// UTC, between two clock reads taken before and after the command.
    /// </summary>
    [Fact]
    public async Task ApprovalRecordsWhoAndWhen()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "apr_who", cancel);
        var a = Seeded.Tenant("tenant-a");
        var (_, invoice) = await DraftAsync(database, a, cancel);
        await using var host = new CommandHost(database);
        var command = new ApprovalCommand(a.Id, invoice, Approver);

        var before = DateTime.UtcNow;
        var approved = await host.SendAsync(command, cancel);
        var after = DateTime.UtcNow;

        Assert.True(approved.Succeeded, approved.ToString());
        Assert.Equal(command.WriteKey, approved.Value);
        await using var read = database.NewContext(a.Id);
        var approval = Assert.Single(await read.Approvals.AsNoTracking().ToListAsync(cancel));
        Assert.Equal(command.WriteKey, approval.Id);
        Assert.Equal(a.Id, approval.TenantId);
        Assert.Equal(invoice, approval.InvoiceId);
        Assert.Equal(Approver, approval.ApprovedBy);
        Assert.Equal(DateTimeKind.Utc, approval.ApprovedAtUtc.Kind);
        Assert.InRange(approval.ApprovedAtUtc, before, after);
    }

    /// <summary>
    /// Rule I3: "approving an invoice that already has an approval fails and writes nothing". The draft issued once;
    /// a second approval command (a new command, a new key) answers <c>AlreadyApproved</c>, naming the invoice's
    /// number, and every table's state is unchanged.
    /// </summary>
    [Fact]
    public async Task SecondApprovalRefused()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "apr_twice", cancel);
        var a = Seeded.Tenant("tenant-a");
        var (_, invoice) = await DraftAsync(database, a, cancel);
        await using var host = new CommandHost(database);
        var first = await host.SendAsync(new ApprovalCommand(a.Id, invoice, Approver), cancel);
        Assert.True(first.Succeeded, first.ToString());
        var before = await database.TableStatesAsync(cancel);

        var second = await host.SendAsync(new ApprovalCommand(a.Id, invoice, "Approver B (synthetic)"), cancel);

        Assert.Equal((CommandErrorCode?)CommandErrorCode.AlreadyApproved, second.Error?.Code);
        Assert.Contains("tenant-a-202611-C01-1", second.Error!.Message, StringComparison.Ordinal);
        Assert.Equal(before, await database.TableStatesAsync(cancel));
    }

    /// <summary>
    /// Rule I3 with rule I5: approving a draft whose run is not its customer's month's latest fails <c>StaleRun</c>,
    /// naming the run, and writes nothing. The draft is priced from the month's run R1; then either a newer run of the
    /// month is settled through the command, or a second run sharing R1's <c>CreatedAtUtc</c> is written as the test's
    /// own data ("a run tied for the latest is not it").
    /// </summary>
    [Theory]
    [InlineData("newer")]
    [InlineData("tied")]
    public async Task ApprovingAStaleDraftIsRefused(string later)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, $"apr_{later}", cancel);
        var a = Seeded.Tenant("tenant-a");
        var (run, invoice) = await DraftAsync(database, a, cancel);
        await using var host = new CommandHost(database);
        if (later == "newer")
        {
            var newer = await host.SendAsync(new SettlementCommand(a.Id, a.Customer, November.FirstDay), cancel);
            Assert.True(newer.Succeeded, newer.ToString());
        }
        else
        {
            await using var write = database.NewContext(a.Id);
            var first = await write.SettlementRuns.AsNoTracking().SingleAsync(r => r.Id == run, cancel);
            write.SettlementRuns.Add(new SettlementRun
            {
                Id = Guid.NewGuid(),
                TenantId = a.Id,
                CustomerId = first.CustomerId,
                BillingMonth = first.BillingMonth,
                CreatedAtUtc = first.CreatedAtUtc,
                GenerationWh = first.GenerationWh,
                SurplusWh = first.SurplusWh,
            });
            await write.SaveChangesAsync(cancel);
        }
        var before = await database.TableStatesAsync(cancel);

        var stale = await host.SendAsync(new ApprovalCommand(a.Id, invoice, Approver), cancel);

        Assert.Equal((CommandErrorCode?)CommandErrorCode.StaleRun, stale.Error?.Code);
        Assert.Contains(run.ToString(), stale.Error!.Message, StringComparison.Ordinal);
        Assert.Equal(before, await database.TableStatesAsync(cancel));
    }

    /// <summary>
    /// Rule I2: "The approval refuses a draft with an item empty: it fails with <c>MissingItems</c>, naming each empty
    /// item, and writes nothing." Tenant A's draft with each item emptied in turn and put back, a name of one
    /// ideographic space among them, then with two empty at once; each approval is refused and leaves every table as it
    /// was. With every item back, the same draft is issued, so nothing else refused it. Tenant B's draft is left with
    /// no line. The items are emptied in the database, as the test's own data: no command writes one empty.
    /// </summary>
    [Fact]
    public async Task ApprovingWithAnItemEmptyIsRefused()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "apr_items", cancel);
        var (a, b) = (Seeded.Tenant("tenant-a"), Seeded.Tenant("tenant-b"));
        var (_, invoice) = await DraftAsync(database, a, cancel);
        var (_, invoiceB) = await DraftAsync(database, b, cancel);
        await using var host = new CommandHost(database);
        await using var write = database.NewContext(a.Id);
        var seller = await write.Tenants.AsNoTracking().SingleAsync(t => t.Id == a.Id, cancel);
        var buyer = await write.Customers.AsNoTracking().SingleAsync(c => c.Id == a.Customer, cancel);
        var line = await write.InvoiceLines.AsNoTracking().FirstAsync(l => l.InvoiceId == invoice, cancel);

        Task<int> SellerName(string name) => write.Tenants.Where(t => t.Id == a.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.LegalName, name), cancel);
        Task<int> Registration(string number) => write.Tenants.Where(t => t.Id == a.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RegistrationNumber, number), cancel);
        Task<int> BuyerName(string name) => write.Customers.Where(c => c.Id == a.Customer)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Name, name), cancel);
        Task<int> Description(string text) => write.InvoiceLines.Where(l => l.Id == line.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.Description, text), cancel);
        Task<int> TaxLineRate(int rate) => write.InvoiceTaxLines.Where(t => t.InvoiceId == invoice)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.TaxRatePercent, rate), cancel);

        async Task RefusedAsync(Guid tenant, Guid draft, string empty)
        {
            var before = await database.TableStatesAsync(cancel);
            var refused = await host.SendAsync(new ApprovalCommand(tenant, draft, Approver), cancel);
            Assert.Equal((CommandErrorCode?)CommandErrorCode.MissingItems, refused.Error?.Code);
            Assert.EndsWith($"empty: {empty}.", refused.Error!.Message, StringComparison.Ordinal);
            Assert.Equal(before, await database.TableStatesAsync(cancel));
        }

        foreach (var (set, emptied, filled, named) in new (Func<string, Task<int>>, string, string, string)[]
        {
            (SellerName, "", seller.LegalName, "the seller's name"),
            (Registration, " ", seller.RegistrationNumber, "the seller's registration number"),
            (BuyerName, "\u3000", buyer.Name, "the buyer's name"),
            (Description, "", line.Description, "a line's description"),
        })
        {
            Assert.Equal(1, await set(emptied));
            await RefusedAsync(a.Id, invoice, named);
            Assert.Equal(1, await set(filled));
        }

        // The draft's one tax line moved to another rate, so its lines' rate has none; with the buyer's name, two items.
        Assert.Equal(1, await TaxLineRate(line.TaxRatePercent + 1));
        await RefusedAsync(a.Id, invoice, $"the tax at {line.TaxRatePercent}%");
        await BuyerName("");
        await RefusedAsync(a.Id, invoice, $"the buyer's name, the tax at {line.TaxRatePercent}%");
        await BuyerName(buyer.Name);
        await TaxLineRate(line.TaxRatePercent);

        var issued = await host.SendAsync(new ApprovalCommand(a.Id, invoice, Approver), cancel);
        Assert.True(issued.Succeeded, issued.ToString());

        await using var writeB = database.NewContext(b.Id);
        Assert.Equal(6, await writeB.InvoiceLines.Where(l => l.InvoiceId == invoiceB).ExecuteDeleteAsync(cancel));
        await RefusedAsync(b.Id, invoiceB, "the lines");
    }

    /// <summary>
    /// The commands' write-key convention: on a retrying host whose first commit answer is lost (the commit reaches
    /// the server, then the wake-up error is thrown in its place), the retry finds the approval its first attempt
    /// wrote, writes nothing, and answers with its id, never <c>AlreadyApproved</c>. Two transactions started, and
    /// one <c>Approvals</c> row stands, with the command's key.
    /// </summary>
    [Fact]
    public async Task ApprovalRetryAfterLostCommitWritesOnce()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "apr_retry", cancel);
        var a = Seeded.Tenant("tenant-a");
        var (_, invoice) = await DraftAsync(database, a, cancel);
        var lost = new LosesTheFirstCommitAnswer();
        await using var host = new CommandHost(database, Quick, lost);
        var command = new ApprovalCommand(a.Id, invoice, Approver);

        var approved = await host.SendAsync(command, cancel);

        Assert.True(approved.Succeeded, approved.ToString());
        Assert.Equal(command.WriteKey, approved.Value);
        Assert.Equal(1, lost.Lost);
        Assert.Equal(2, host.TransactionsStarted);
        await using var read = database.NewContext(a.Id);
        Assert.Equal(command.WriteKey, Assert.Single(await read.Approvals.AsNoTracking().ToListAsync(cancel)).Id);
    }

    /// <summary>
    /// Two approvals of one draft at once issue it once. The first command is held just after its query for the
    /// invoice's approval, where it starts the second, of the same draft, on a host and connection of its own, and
    /// waits until the second has passed the same query; then both go on, both having found no approval. The second
    /// insert waits on the first's key in the unique index on <c>InvoiceId</c> and loses it: <c>ConcurrentWrite</c>
    /// naming the <c>Approval</c> record, never the database's error. One <c>Approvals</c> row stands, the winner's;
    /// the loser sent again answers <c>AlreadyApproved</c>. Neither host retries. The test prints which command won.
    /// </summary>
    [Fact]
    public async Task TwoApprovalsAtOnceIssueOnce()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "apr_race", cancel);
        var a = Seeded.Tenant("tenant-a");
        var (_, invoice) = await DraftAsync(database, a, cancel);
        var arrival = new SignalsAfter(IsApprovalCheckQuery);
        await using var secondHost = new CommandHost(database, null, arrival);
        var secondCommand = new ApprovalCommand(a.Id, invoice, "Approver B (synthetic)");
        Task<CommandResult<Guid>>? second = null;
        var meet = new MeetsAnotherCommandAfter(
            IsApprovalCheckQuery,
            () => second = secondHost.SendAsync(secondCommand, CancellationToken.None),
            arrival.Passed, PollTimeout);
        await using var firstHost = new CommandHost(database, null, meet);
        var firstCommand = new ApprovalCommand(a.Id, invoice, Approver);

        var first = await firstHost.SendAsync(firstCommand, cancel);
        Assert.True(meet.Other is not null, $"The first approval never reached its approval check; its answer: {first}");
        await meet.Other;
        Assert.True(second is not null, $"The second approval was never sent; the first's answer: {first}");
        var secondResult = await second;

        Assert.False(meet.TimedOut, "The second approval did not reach its approval check while the first was held.");
        var (winner, loser, loserCommand, won) = first.Succeeded
            ? (first, secondResult, secondCommand, "the first")
            : (secondResult, first, firstCommand, "the second");
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"Two approvals at once: {won} approval won; the first answered {first}, the second {secondResult}.");
        Assert.True(winner.Succeeded, winner.ToString());
        Assert.Equal((CommandErrorCode?)CommandErrorCode.ConcurrentWrite, loser.Error?.Code);
        Assert.Contains("the Approval record", loser.Error!.Message, StringComparison.Ordinal);
        await using (var read = database.NewContext(a.Id))
        {
            Assert.Equal(winner.Value, Assert.Single(await read.Approvals.AsNoTracking().ToListAsync(cancel)).Id);
        }

        await using var again = new CommandHost(database);
        var resent = await again.SendAsync(loserCommand, cancel);
        Assert.Equal((CommandErrorCode?)CommandErrorCode.AlreadyApproved, resent.Error?.Code);
    }

    /// <summary>
    /// The commands paragraph of SPEC.md section 2: "An approval and an invoicing command that rebuilds the same draft,
    /// sent at once, meet at the approval's reference to that draft: the one whose write comes second fails with
    /// <c>ConcurrentWrite</c>, naming the invoice, and writes nothing." The draft is rebuilt from the same run, the
    /// month's latest (the invoicing command sent again on it deletes the draft and writes it again with its number),
    /// so the approval's latest-run check passes in either order. Each order commits first once:
    /// <list type="bullet">
    /// <item>approval first: the invoicing command is held just after its query for the month's draft, its SNAPSHOT
    /// view begun with the draft not issued, while the approval completes; then its delete of the draft meets the
    /// committed approval. The month holds the issued old draft, its lines and its approval;</item>
    /// <item>rebuild first: the approval is held just after its query for the month's runs, every check passed, while
    /// the invoicing command completes; then its insert refers to an invoice that is gone. The month holds the rebuilt
    /// draft with its number and no approval, and the approval sent again answers <c>NotFound</c>.</item>
    /// </list>
    /// The one second answers <c>ConcurrentWrite</c> naming the <c>Invoice</c>, never an exception: the approval, the
    /// record its insert refers to (SQL Server's error 547 on that foreign key); the rebuild, its own record (a SNAPSHOT
    /// update conflict, 3960, whose message names the <c>Approvals</c> table its foreign-key check read). Neither host
    /// retries. The test prints both answers.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ApprovalRacingARebuildAnswersConcurrentWrite(bool approvalFirst)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, approvalFirst ? "apr_rb_a" : "apr_rb_r", cancel);
        var a = Seeded.Tenant("tenant-a");
        var (run, invoice) = await DraftAsync(database, a, cancel);
        var approval = new ApprovalCommand(a.Id, invoice, Approver);
        var rebuild = new InvoicingCommand(a.Id, run);
        var session = new SessionOf();
        Task<CommandResult<Guid>>? other = null;
        CommandResult<Guid> held;
        bool timedOut;
        if (approvalFirst)
        {
            await using var approvals = new CommandHost(database, null, session);
            var hold = new StartsAnotherCommandAfter(
                IsDraftQuery, () => other = approvals.SendAsync(approval, CancellationToken.None),
                session, database.ConnectionString, PollTimeout);
            await using var rebuilds = new CommandHost(database, null, hold);
            held = await rebuilds.SendAsync(rebuild, cancel);
            Assert.True(hold.Other is not null, $"The invoicing command never reached its draft query; its answer: {held}");
            await hold.Other;
            timedOut = hold.TimedOut;
        }
        else
        {
            await using var rebuilds = new CommandHost(database, null, session);
            var hold = new StartsAnotherCommandAfter(
                IsMonthsRunsQuery, () => other = rebuilds.SendAsync(rebuild, CancellationToken.None),
                session, database.ConnectionString, PollTimeout);
            await using var approvals = new CommandHost(database, null, hold);
            held = await approvals.SendAsync(approval, cancel);
            Assert.True(hold.Other is not null, $"The approval never reached its query for the month's runs; its answer: {held}");
            await hold.Other;
            timedOut = hold.TimedOut;
        }
        Assert.True(other is not null, $"The other command was never sent; the held one's answer: {held}");
        var firstDone = await other;
        var (approvalResult, rebuildResult) = approvalFirst ? (firstDone, held) : (held, firstDone);

        TestContext.Current.TestOutputHelper?.WriteLine(
            $"{(approvalFirst ? "Approval" : "Rebuild")} committed first: the approval answered {approvalResult}, "
            + $"the rebuild {rebuildResult}.");
        Assert.False(timedOut, "The other command did not complete while the held one waited.");
        var (winner, loser) = approvalFirst ? (approvalResult, rebuildResult) : (rebuildResult, approvalResult);
        Assert.True(winner.Succeeded, winner.ToString());
        Assert.Equal((CommandErrorCode?)CommandErrorCode.ConcurrentWrite, loser.Error?.Code);
        // Measured: the approval's insert after the rebuild meets the foreign key to Invoice (547); the rebuild's delete
        // after the approval meets a SNAPSHOT update conflict (3960), answered with the invoicing command's own record.
        Assert.Contains("the Invoice record", loser.Error!.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(nameof(Approval), loser.Error.Message, StringComparison.Ordinal);

        await using var read = database.NewContext(a.Id);
        var standing = Assert.Single(await read.Invoices.AsNoTracking().ToListAsync(cancel));
        Assert.Equal("tenant-a-202611-C01-1", standing.Number);
        Assert.Equal(6, await read.InvoiceLines.CountAsync(cancel));
        Assert.Equal(1, await read.InvoiceTaxLines.CountAsync(cancel));
        if (approvalFirst)
        {
            Assert.Equal(invoice, standing.Id);
            Assert.Equal(invoice, Assert.Single(await read.Approvals.AsNoTracking().ToListAsync(cancel)).InvoiceId);
        }
        else
        {
            Assert.Equal(rebuildResult.Value, standing.Id);
            Assert.False(await read.Approvals.AnyAsync(cancel));
            await using var again = new CommandHost(database);
            var resent = await again.SendAsync(approval, cancel);
            Assert.Equal((CommandErrorCode?)CommandErrorCode.NotFound, resent.Error?.Code);
        }
    }

    /// <summary>
    /// The approval's lock scope across tenants: it takes no range lock and no lock on another tenant's rows. Tenant
    /// A's approval is held after its insert, just before its commit, its locks still held; meanwhile tenant B's
    /// approval of its own draft and a reading command of tenant B complete, and neither session is seen waiting on a
    /// lock. Then tenant A's approval commits. The test prints what it saw.
    /// </summary>
    [Fact]
    public async Task ApprovalLeavesOtherTenantsFree()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "apr_free", cancel);
        var a = Seeded.Tenant("tenant-a");
        var b = Seeded.Tenant("tenant-b");
        var (_, invoiceA) = await DraftAsync(database, a, cancel);
        var (_, invoiceB) = await DraftAsync(database, b, cancel);
        var session = new SessionOf();
        await using var tenantB = new CommandHost(database, null, session);
        CommandResult<Guid>? approvalB = null;
        CommandResult<int>? readingB = null;
        var hold = new StartsAnotherCommandBeforeCommit(
            async () =>
            {
                approvalB = await tenantB.SendAsync(new ApprovalCommand(b.Id, invoiceB, "Approver B (synthetic)"), CancellationToken.None);
                readingB = await tenantB.SendAsync(new ReadingCommand(b.Id,
                    [new ReadingValue(ReadingSource.Plant, b.Plant, November.HalfHours().First(), 5)]),
                    CancellationToken.None);
            },
            session, database.ConnectionString, PollTimeout);
        await using var tenantA = new CommandHost(database, null, hold);

        var approvalA = await tenantA.SendAsync(new ApprovalCommand(a.Id, invoiceA, Approver), cancel);
        Assert.True(hold.Other is not null, $"Tenant A's approval never reached its commit; its answer: {approvalA}");
        await hold.Other;

        TestContext.Current.TestOutputHelper?.WriteLine(
            $"Tenant B while tenant A's approval was held before its commit: completed: {(hold.TimedOut ? "no" : "yes")}; "
            + $"seen waiting on a lock: {(hold.SeenWaiting is null ? "no" : "yes")}; its approval answered "
            + $"{approvalB?.ToString() ?? "nothing"}, its reading {readingB?.ToString() ?? "nothing"}.");
        Assert.False(hold.TimedOut, "Tenant B's commands did not complete while tenant A's approval was held.");
        Assert.Null(hold.SeenWaiting);
        Assert.True(approvalB?.Succeeded, approvalB?.ToString());
        Assert.True(readingB?.Succeeded, readingB?.ToString());
        Assert.True(approvalA.Succeeded, approvalA.ToString());
    }
}
