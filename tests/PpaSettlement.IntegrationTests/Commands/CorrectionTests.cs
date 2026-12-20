using System.Data.Common;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PpaSettlement.Core;
using PpaSettlement.Data.Commands;
using PpaSettlement.Data.Entities;
using PpaSettlement.IntegrationTests.Fixtures;
using static PpaSettlement.IntegrationTests.Commands.MonthOfReadings;

namespace PpaSettlement.IntegrationTests.Commands;

/// <summary>
/// The invoicing command's correction of an issued month (SPEC.md rules I1, I4, I5 and I6, and section 2's
/// <c>Invoice</c>): after an issue, a corrected reading, the month settled again and its new run invoiced write a new
/// draft that restates every site from the new run, with <c>CorrectsInvoiceId</c> the current invoice and the next
/// number in the month, and leave every issued row as it was. Every row is written through the commands. Tenant A's
/// November is the month: the plant 1,000 Wh and the sites 400, 700 and 200 Wh in every half-hour
/// (<see cref="DraftAsync"/>); each correction writes a new value of site S01's first half-hour.
/// </summary>
[Trait("Kind", "integration")]
[Collection(SqlServerCollection.Name)]
public sealed class CorrectionTests(SqlServerFixture sql)
{
    /// <summary>How long a command is held for another to complete, or to reach the point it is held at.</summary>
    private static readonly TimeSpan PollTimeout = TimeSpan.FromSeconds(20);

    /// <summary>The month the tests invoice, as the records store it.</summary>
    private static readonly DateOnly Month = new(2026, 11, 1);

    /// <summary>The invoicing command's query for the month's invoices, the one that finds the month's draft.</summary>
    private static bool IsDraftQuery(DbCommand command) =>
        command.CommandText.Contains("FROM [Invoices]", StringComparison.Ordinal)
        && command.CommandText.Contains("[Approvals]", StringComparison.Ordinal);

    /// <summary>
    /// Rule I5: "the invoicing command builds a new invoice from that run with <c>CorrectsInvoiceId</c> set to the
    /// current invoice ... It restates every item in full, with the next number in the month", and its invariant, "the
    /// corrected invoice's rows are unchanged". Tenant A's November issued as I1, numbered
    /// <c>tenant-a-202611-C01-1</c>; S01's first half-hour corrected to 500 Wh (its version 2), the month settled again
    /// and the new run invoiced. The new invoice is a draft numbered <c>tenant-a-202611-C01-2</c> that corrects I1 and
    /// prices the new run, its six lines restating every site from that run's allocations (summed by the test's own
    /// query), and I1's invoice, lines, tax line and approval read the same, row by row, before and after.
    /// </summary>
    [Fact]
    public async Task CorrectionLeavesOriginalUnchanged()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "cor_orig", cancel);
        var a = Seeded.Tenant("tenant-a");
        var (firstRun, i1) = await IssuedAsync(database, a, cancel);
        var before = await InvoiceRowsAsync(database, a, i1, cancel);

        var (run, correction) = await CorrectAsync(database, a, 500, cancel);

        var invoice = await InvoiceAsync(database, a, correction, cancel);
        Assert.Equal("tenant-a-202611-C01-2", invoice.Number);
        Assert.Equal(i1, invoice.CorrectsInvoiceId);
        Assert.Equal(run, invoice.SettlementRunId);
        Assert.False(await IsIssuedAsync(database, a, correction, cancel));
        var sums = await SiteSumsAsync(database, a, run, cancel);
        Assert.NotEqual(await SiteSumsAsync(database, a, firstRun, cancel), sums);
        Assert.Equal(3, sums.Count);
        Assert.Equal(
            sums.SelectMany(s => new[] { (s.Site, LineKind.Ppa, s.PpaWh), (s.Site, LineKind.TopUp, s.TopUpWh) })
                .Order().ToList(),
            (await LinesAsync(database, a, correction, cancel)).Select(l => (l.SiteId, l.Kind, l.EnergyWh)).Order().ToList());
        Assert.Equal(before, await InvoiceRowsAsync(database, a, i1, cancel));
    }

    /// <summary>
    /// Rule I5: "Only the current invoice can be corrected", and its test's words: "after two corrections, each new
    /// invoice's <c>CorrectsInvoiceId</c> names the invoice current at that moment, never a superseded one". I1 issued;
    /// a first correction, C1, invoiced and issued; a second, C2, invoiced. C1 corrects I1 and C2 corrects C1, numbered
    /// <c>-2</c> and <c>-3</c>.
    /// </summary>
    [Fact]
    public async Task OnlyCurrentInvoiceCanBeCorrected()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "cor_current", cancel);
        var a = Seeded.Tenant("tenant-a");
        var (_, i1) = await IssuedAsync(database, a, cancel);
        var (_, c1) = await CorrectAsync(database, a, 500, cancel);
        await ApproveAsync(database, a, c1, cancel);

        var (_, c2) = await CorrectAsync(database, a, 600, cancel);

        var first = await InvoiceAsync(database, a, c1, cancel);
        var second = await InvoiceAsync(database, a, c2, cancel);
        Assert.Equal((i1, "tenant-a-202611-C01-2"), (first.CorrectsInvoiceId!.Value, first.Number));
        Assert.Equal((c1, "tenant-a-202611-C01-3"), (second.CorrectsInvoiceId!.Value, second.Number));
    }

    /// <summary>
    /// Rule I1's invariant: "per customer and month, at most one draft, and at most one issued invoice that no other
    /// corrects", with the chain's current invoice always there once the month is issued. Read by the test's own
    /// query after each step: I1 issued; a correction C1 invoiced, then issued; a second correction invoiced. Each time
    /// the month holds at most one draft and exactly one issued invoice that no issued invoice corrects: I1, I1, C1,
    /// then C1.
    /// </summary>
    [Fact]
    public async Task OneCurrentInvoicePerCustomerMonth()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "cor_one", cancel);
        var a = Seeded.Tenant("tenant-a");
        var (_, i1) = await IssuedAsync(database, a, cancel);
        await AssertOneCurrentAsync(database, a, i1, drafts: 0, cancel);

        var (_, c1) = await CorrectAsync(database, a, 500, cancel);
        await AssertOneCurrentAsync(database, a, i1, drafts: 1, cancel);
        await ApproveAsync(database, a, c1, cancel);
        await AssertOneCurrentAsync(database, a, c1, drafts: 0, cancel);
        await CorrectAsync(database, a, 600, cancel);
        await AssertOneCurrentAsync(database, a, c1, drafts: 1, cancel);
    }

    /// <summary>
    /// Rule I4: "an invoice with an approval, its lines, its tax lines and the approval are never updated or deleted".
    /// After I1 is issued, every command runs in the chain's order: a reading (S01's first half-hour corrected), a
    /// settlement, an invoicing that corrects I1, the correction's approval, and a second approval of I1, which answers
    /// <c>AlreadyApproved</c>. After each, I1's invoice, its six lines, its tax line and its approval read the same, row
    /// by row and every column; and I1 still has exactly six lines and one tax line, so a row added under it shows too.
    /// </summary>
    [Fact]
    public async Task IssuedInvoiceRowsUnchangedAfterLaterCommands()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "cor_rows", cancel);
        var a = Seeded.Tenant("tenant-a");
        var (_, i1) = await IssuedAsync(database, a, cancel);
        var before = await InvoiceRowsAsync(database, a, i1, cancel);
        await AssertLineCountsAsync(database, a, i1, cancel);
        await using var host = new CommandHost(database);
        var s01 = (await SitesAsync(database, a.Id, cancel))["S01"];

        var steps = new List<(string Name, Func<Task<ICommandResult>> Send)>();
        Guid run = default, correction = default;
        steps.Add(("the reading", async () => await host.SendAsync(new ReadingCommand(a.Id,
            [new ReadingValue(ReadingSource.Site, s01, November.HalfHours().First(), 500)]), cancel)));
        steps.Add(("the settlement", async () =>
        {
            var result = await host.SendAsync(new SettlementCommand(a.Id, a.Customer, November.FirstDay), cancel);
            run = result.Succeeded ? result.Value : default;
            return result;
        }
        ));
        steps.Add(("the correction's invoicing", async () =>
        {
            var result = await host.SendAsync(new InvoicingCommand(a.Id, run), cancel);
            correction = result.Succeeded ? result.Value : default;
            return result;
        }
        ));
        steps.Add(("the correction's approval", async () =>
            await host.SendAsync(new ApprovalCommand(a.Id, correction, "Approver B (synthetic)"), cancel)));
        foreach (var (name, send) in steps)
        {
            var result = await send();
            Assert.True(result.Error is null, $"{name}: {result.Error}");
            Assert.Equal(before, await InvoiceRowsAsync(database, a, i1, cancel));
            await AssertLineCountsAsync(database, a, i1, cancel);
        }
        var again = await host.SendAsync(new ApprovalCommand(a.Id, i1, "Approver C (synthetic)"), cancel);
        Assert.Equal((CommandErrorCode?)CommandErrorCode.AlreadyApproved, again.Error?.Code);
        Assert.Equal(before, await InvoiceRowsAsync(database, a, i1, cancel));
        await AssertLineCountsAsync(database, a, i1, cancel);
        Assert.Equal(i1, (await InvoiceAsync(database, a, correction, cancel)).CorrectsInvoiceId);
    }

    /// <summary>
    /// Rule I6's invariant: "an issued invoice's lines can be recomputed from its own run's allocations and the unit
    /// prices and rate copied onto its lines, with the same result". I1 issued, then corrected from a newer run (S01's
    /// first half-hour at 500 Wh) and the correction issued. For each issued invoice, each line's Wh is its own run's
    /// month sum for its site and kind, summed by the test's own query, and its amount floor(Wh × price / 1,000) at the
    /// price on the line; every site of the run has its two lines. The two runs' sums differ, so a line priced from the
    /// other run would not match.
    /// </summary>
    [Fact]
    public async Task InvoiceRecomputesFromItsRun()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "cor_recompute", cancel);
        var a = Seeded.Tenant("tenant-a");
        var (firstRun, i1) = await IssuedAsync(database, a, cancel);
        var (secondRun, c1) = await CorrectAsync(database, a, 500, cancel);
        await ApproveAsync(database, a, c1, cancel);
        Assert.NotEqual(await SiteSumsAsync(database, a, firstRun, cancel), await SiteSumsAsync(database, a, secondRun, cancel));

        foreach (var invoice in new[] { i1, c1 })
        {
            Assert.True(await IsIssuedAsync(database, a, invoice, cancel));
            var run = (await InvoiceAsync(database, a, invoice, cancel)).SettlementRunId;
            var sums = (await SiteSumsAsync(database, a, run, cancel)).ToDictionary(s => s.Site);
            var lines = await LinesAsync(database, a, invoice, cancel);
            Assert.Equal(sums.Count * 2, lines.Count);
            foreach (var line in lines)
            {
                var sum = sums[line.SiteId];
                var wh = line.Kind == LineKind.Ppa ? sum.PpaWh : sum.TopUpWh;
                Assert.Equal(wh, line.EnergyWh);
                Assert.Equal(Math.Floor(wh * line.UnitPriceYenPerKwh / 1_000m), line.AmountYen);
            }
        }
    }

    /// <summary>
    /// Section 2's <c>Invoice.Number</c>, "a rebuilt draft keeps its n", for a correction: I1 issued, a correction
    /// invoiced (<c>tenant-a-202611-C01-2</c>, correcting I1), then the month corrected again and settled once more and
    /// the newest run invoiced. The month holds I1 and one draft, which prices the newest run and keeps
    /// <c>tenant-a-202611-C01-2</c> and I1 as its target; the first correction draft's rows are gone.
    /// </summary>
    [Fact]
    public async Task RebuiltCorrectionKeepsItsNumberAndTarget()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "cor_rebuilt", cancel);
        var a = Seeded.Tenant("tenant-a");
        var (_, i1) = await IssuedAsync(database, a, cancel);
        var (_, first) = await CorrectAsync(database, a, 500, cancel);

        var (newest, rebuilt) = await CorrectAsync(database, a, 600, cancel);

        var draft = await OneDraftBesideAsync(database, a, i1, cancel);
        Assert.Equal(rebuilt, draft.Id);
        Assert.Equal(newest, draft.SettlementRunId);
        Assert.Equal(("tenant-a-202611-C01-2", (Guid?)i1), (draft.Number, draft.CorrectsInvoiceId));
        await using var read = database.NewContext(a.Id);
        Assert.False(await read.Invoices.AnyAsync(i => i.Id == first, cancel));
    }

    /// <summary>
    /// Two invoicing commands of an issued month at once leave one correction draft; the loser answers
    /// <c>ConcurrentWrite</c> and writes nothing, as <c>TwoInvoicingCommandsLeaveOneDraft</c> asserts for a first
    /// draft. I1 issued, S01's first half-hour corrected and the month settled again; in the second case the new run is
    /// invoiced once first, so the month has an earlier correction draft. The first command is held just after its
    /// query for the month's invoices, where it starts the second, of the same run, on a host and connection of its
    /// own, and waits until the second has passed the same query; then both go on, both views begun before either
    /// writes. Both fix the same number, the current invoice's n plus one. With no earlier correction draft, the
    /// loser's insert waits on the winner's key (<c>TenantId</c>, <c>Number</c>) and loses it (SQL Server's 2601, the
    /// unique index of <c>Invoices</c>); with one, the loser's delete of it meets the winner's (a SNAPSHOT update
    /// conflict, 3960, answered with the invoicing command's own record). Either way the month holds I1 and one draft,
    /// numbered <c>tenant-a-202611-C01-2</c> and correcting I1, and sending the loser's command again rebuilds it with
    /// that number and target. Neither host retries. The test prints both answers.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TwoCorrectionsAtOnceLeaveOneDraft(bool earlierCorrection)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, earlierCorrection ? "cor_race_d" : "cor_race", cancel);
        var a = Seeded.Tenant("tenant-a");
        var (_, i1) = await IssuedAsync(database, a, cancel);
        var run = await CorrectedRunAsync(database, a, 500, cancel);
        if (earlierCorrection)
        {
            await using var earlier = new CommandHost(database);
            Assert.True((await earlier.SendAsync(new InvoicingCommand(a.Id, run), cancel)).Succeeded);
        }
        var arrival = new SignalsAfter(IsDraftQuery);
        await using var secondHost = new CommandHost(database, null, arrival);
        Task<CommandResult<Guid>>? second = null;
        var meet = new MeetsAnotherCommandAfter(
            IsDraftQuery,
            () => second = secondHost.SendAsync(new InvoicingCommand(a.Id, run), CancellationToken.None),
            arrival.Passed, PollTimeout);
        await using var firstHost = new CommandHost(database, null, meet);

        var first = await firstHost.SendAsync(new InvoicingCommand(a.Id, run), cancel);
        Assert.True(meet.Other is not null, $"The first command never reached its draft query; its answer: {first}");
        await meet.Other;
        Assert.True(second is not null, $"The second command was never sent; the first command's answer: {first}");
        var secondResult = await second;

        TestContext.Current.TestOutputHelper?.WriteLine(
            $"{(earlierCorrection ? "An earlier correction draft" : "No earlier correction draft")}: the first answered "
            + $"{first}, the second {secondResult}; transactions: the first's {firstHost.TransactionsStarted}, the "
            + $"second's {secondHost.TransactionsStarted}.");
        Assert.False(meet.TimedOut, "The second command did not reach the month's draft query while the first was held.");
        var (winner, loser) = first.Succeeded ? (first, secondResult) : (secondResult, first);
        Assert.True(winner.Succeeded, winner.ToString());
        Assert.Equal((CommandErrorCode?)CommandErrorCode.ConcurrentWrite, loser.Error?.Code);
        Assert.Equal(
            earlierCorrection
                ? "Another command's write changed what this command read after it began, and this command's write of "
                  + "the Invoice record lost to it; nothing was written. Sent again, the command runs on what the other "
                  + "wrote."
                : "Another command's write took a unique key of the Invoice record first; nothing was written. Sent "
                  + "again, the command runs on what the other wrote.",
            loser.Error!.Message);
        Assert.Equal((1, 1), (firstHost.TransactionsStarted, secondHost.TransactionsStarted));
        var draft = await OneDraftBesideAsync(database, a, i1, cancel);
        Assert.Equal(winner.Value, draft.Id);
        Assert.Equal(("tenant-a-202611-C01-2", (Guid?)i1), (draft.Number, draft.CorrectsInvoiceId));

        await using var again = new CommandHost(database);
        var resent = await again.SendAsync(new InvoicingCommand(a.Id, run), cancel);
        Assert.True(resent.Succeeded, resent.ToString());
        var rebuilt = await OneDraftBesideAsync(database, a, i1, cancel);
        Assert.Equal(resent.Value, rebuilt.Id);
        Assert.Equal(("tenant-a-202611-C01-2", (Guid?)i1), (rebuilt.Number, rebuilt.CorrectsInvoiceId));
    }

    /// <summary>
    /// The correction's lock scope across tenants: it takes no read lock and no lock on another tenant's rows. Tenant
    /// A's November issued, corrected and settled again; tenant B's November written and settled. Tenant A's correction
    /// is held after its draft's insert, just before its commit, its locks still held; meanwhile tenant B's invoicing of
    /// its run and its approval of that draft complete, and neither session is seen waiting on a lock. Then tenant A's
    /// correction commits, numbered <c>tenant-a-202611-C01-2</c>. The test prints what it saw.
    /// </summary>
    [Fact]
    public async Task CorrectionLeavesOtherTenantsFree()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "cor_free", cancel);
        var a = Seeded.Tenant("tenant-a");
        var b = Seeded.Tenant("tenant-b");
        var (_, i1) = await IssuedAsync(database, a, cancel);
        var runA = await CorrectedRunAsync(database, a, 500, cancel);
        Guid runB;
        await using (var settle = new CommandHost(database))
        {
            await WriteMonthAsync(settle, b, await SitesAsync(database, b.Id, cancel), 1_000, [400, 700, 200], cancel);
            var settled = await settle.SendAsync(new SettlementCommand(b.Id, b.Customer, November.FirstDay), cancel);
            Assert.True(settled.Succeeded, settled.ToString());
            runB = settled.Value;
        }
        var session = new SessionOf();
        await using var tenantB = new CommandHost(database, null, session);
        CommandResult<Guid>? invoicingB = null;
        CommandResult<Guid>? approvalB = null;
        var hold = new StartsAnotherCommandBeforeCommit(
            async () =>
            {
                invoicingB = await tenantB.SendAsync(new InvoicingCommand(b.Id, runB), CancellationToken.None);
                if (invoicingB.Succeeded)
                {
                    approvalB = await tenantB.SendAsync(
                        new ApprovalCommand(b.Id, invoicingB.Value, "Approver B (synthetic)"), CancellationToken.None);
                }
            },
            session, database.ConnectionString, PollTimeout);
        await using var tenantA = new CommandHost(database, null, hold);

        var correction = await tenantA.SendAsync(new InvoicingCommand(a.Id, runA), cancel);
        Assert.True(hold.Other is not null, $"Tenant A's correction never reached its commit; its answer: {correction}");
        await hold.Other;

        TestContext.Current.TestOutputHelper?.WriteLine(
            $"Tenant B while tenant A's correction was held before its commit: completed: {(hold.TimedOut ? "no" : "yes")}; "
            + $"seen waiting on a lock: {(hold.SeenWaiting is null ? "no" : "yes")}; its invoicing answered "
            + $"{invoicingB?.ToString() ?? "nothing"}, its approval {approvalB?.ToString() ?? "nothing"}; tenant A's "
            + $"correction {correction}.");
        Assert.False(hold.TimedOut, "Tenant B's commands did not complete while tenant A's correction was held.");
        Assert.Null(hold.SeenWaiting);
        Assert.True(invoicingB?.Succeeded, invoicingB?.ToString());
        Assert.True(approvalB?.Succeeded, approvalB?.ToString());
        Assert.True(correction.Succeeded, correction.ToString());
        var invoice = await InvoiceAsync(database, a, correction.Value, cancel);
        Assert.Equal(("tenant-a-202611-C01-2", (Guid?)i1), (invoice.Number, invoice.CorrectsInvoiceId));
    }

    /// <summary>
    /// A correction's run: S01's first half-hour of November written once more through the reading command, at
    /// <paramref name="s01Wh"/> (its next version), and the month settled again; the new run's id.
    /// </summary>
    private static async Task<Guid> CorrectedRunAsync(
        TestDatabase database, Seeded.TenantIds tenant, long s01Wh, CancellationToken cancel)
    {
        await using var host = new CommandHost(database);
        var s01 = (await SitesAsync(database, tenant.Id, cancel))["S01"];
        var written = await host.SendAsync(new ReadingCommand(tenant.Id,
            [new ReadingValue(ReadingSource.Site, s01, November.HalfHours().First(), s01Wh)]), cancel);
        Assert.True(written.Succeeded, written.ToString());
        var run = await host.SendAsync(new SettlementCommand(tenant.Id, tenant.Customer, November.FirstDay), cancel);
        Assert.True(run.Succeeded, run.ToString());
        return run.Value;
    }

    /// <summary>A correction's run (<see cref="CorrectedRunAsync"/>) invoiced; the run's and the new draft's ids.</summary>
    private static async Task<(Guid Run, Guid Invoice)> CorrectAsync(
        TestDatabase database, Seeded.TenantIds tenant, long s01Wh, CancellationToken cancel)
    {
        var run = await CorrectedRunAsync(database, tenant, s01Wh, cancel);
        await using var host = new CommandHost(database);
        var invoice = await host.SendAsync(new InvoicingCommand(tenant.Id, run), cancel);
        Assert.True(invoice.Succeeded, invoice.ToString());
        return (run, invoice.Value);
    }

    /// <summary>The draft issued through the approval command.</summary>
    private static async Task ApproveAsync(TestDatabase database, Seeded.TenantIds tenant, Guid invoice, CancellationToken cancel)
    {
        await using var host = new CommandHost(database);
        var approved = await host.SendAsync(new ApprovalCommand(tenant.Id, invoice, "Approver B (synthetic)"), cancel);
        Assert.True(approved.Succeeded, approved.ToString());
    }

    /// <summary>
    /// Every row of the invoice, its lines, its tax lines and its approval, read untracked through the tenant's filter,
    /// each as its record's name and every column's value, in a fixed order: two equal results mean none of these rows
    /// was added, changed or deleted between them.
    /// </summary>
    private static async Task<List<string>> InvoiceRowsAsync(
        TestDatabase database, Seeded.TenantIds tenant, Guid invoice, CancellationToken cancel)
    {
        await using var read = database.NewContext(tenant.Id);
        var rows = new List<object>();
        rows.AddRange(await read.Invoices.AsNoTracking().Where(i => i.Id == invoice).ToListAsync(cancel));
        rows.AddRange((await read.InvoiceLines.AsNoTracking().Where(l => l.InvoiceId == invoice).ToListAsync(cancel))
            .OrderBy(l => l.Id));
        rows.AddRange((await read.InvoiceTaxLines.AsNoTracking().Where(t => t.InvoiceId == invoice).ToListAsync(cancel))
            .OrderBy(t => t.Id));
        rows.AddRange(await read.Approvals.AsNoTracking().Where(x => x.InvoiceId == invoice).ToListAsync(cancel));
        return rows.Select(row => $"{row.GetType().Name}: " + string.Join("; ", read.Entry(row).Properties
            .OrderBy(p => p.Metadata.Name, StringComparer.Ordinal)
            .Select(p => $"{p.Metadata.Name}={Text(p.CurrentValue)}"))).ToList();
    }

    /// <summary>A column's value as text that keeps every digit, a time to its tick.</summary>
    private static string Text(object? value) => value switch
    {
        null => "null",
        DateTime time => time.ToString("O", CultureInfo.InvariantCulture),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };

    /// <summary>The invoice has exactly its six lines and one tax line, so a row added under it shows.</summary>
    private static async Task AssertLineCountsAsync(
        TestDatabase database, Seeded.TenantIds tenant, Guid invoice, CancellationToken cancel)
    {
        await using var read = database.NewContext(tenant.Id);
        Assert.Equal(6, await read.InvoiceLines.CountAsync(l => l.InvoiceId == invoice, cancel));
        Assert.Equal(1, await read.InvoiceTaxLines.CountAsync(t => t.InvoiceId == invoice, cancel));
    }

    /// <summary>
    /// Rule I1's invariant, read by the test's own query over the tenant's month: <paramref name="drafts"/> drafts (at
    /// most one), and exactly one issued invoice that no issued invoice corrects, <paramref name="current"/>.
    /// </summary>
    private static async Task AssertOneCurrentAsync(
        TestDatabase database, Seeded.TenantIds tenant, Guid current, int drafts, CancellationToken cancel)
    {
        await using var read = database.NewContext(tenant.Id);
        var month = await read.Invoices.AsNoTracking()
            .Where(i => i.CustomerId == tenant.Customer && i.BillingMonth == Month)
            .Select(i => new { i.Id, i.CorrectsInvoiceId, Issued = read.Approvals.Any(x => x.InvoiceId == i.Id) })
            .ToListAsync(cancel);
        var issued = month.Where(i => i.Issued).ToList();
        Assert.Equal(drafts, month.Count(i => !i.Issued));
        var uncorrected = issued.Where(i => !issued.Any(o => o.CorrectsInvoiceId == i.Id)).Select(i => i.Id).ToList();
        Assert.Equal([current], uncorrected);
    }

    /// <summary>
    /// The month's one draft, after checking that the tenant's invoices are the issued <paramref name="issued"/> and
    /// that draft, each with its 6 lines and 1 tax line, and no other line, tax line or approval.
    /// </summary>
    private static async Task<Invoice> OneDraftBesideAsync(
        TestDatabase database, Seeded.TenantIds tenant, Guid issued, CancellationToken cancel)
    {
        await using var read = database.NewContext(tenant.Id);
        var invoices = await read.Invoices.AsNoTracking().ToListAsync(cancel);
        Assert.Equal(2, invoices.Count);
        Assert.Equal(issued, Assert.Single(await read.Approvals.AsNoTracking().ToListAsync(cancel)).InvoiceId);
        var draft = Assert.Single(invoices, i => i.Id != issued);
        Assert.Equal(6, await read.InvoiceLines.CountAsync(l => l.InvoiceId == draft.Id, cancel));
        Assert.Equal(1, await read.InvoiceTaxLines.CountAsync(t => t.InvoiceId == draft.Id, cancel));
        Assert.Equal(12, await read.InvoiceLines.CountAsync(cancel));
        Assert.Equal(2, await read.InvoiceTaxLines.CountAsync(cancel));
        return draft;
    }

    private static async Task<Invoice> InvoiceAsync(
        TestDatabase database, Seeded.TenantIds tenant, Guid invoice, CancellationToken cancel)
    {
        await using var read = database.NewContext(tenant.Id);
        return await read.Invoices.AsNoTracking().SingleAsync(i => i.Id == invoice, cancel);
    }

    private static async Task<bool> IsIssuedAsync(
        TestDatabase database, Seeded.TenantIds tenant, Guid invoice, CancellationToken cancel)
    {
        await using var read = database.NewContext(tenant.Id);
        return await read.Approvals.AnyAsync(x => x.InvoiceId == invoice, cancel);
    }

    private static async Task<List<InvoiceLine>> LinesAsync(
        TestDatabase database, Seeded.TenantIds tenant, Guid invoice, CancellationToken cancel)
    {
        await using var read = database.NewContext(tenant.Id);
        return await read.InvoiceLines.AsNoTracking().Where(l => l.InvoiceId == invoice).ToListAsync(cancel);
    }

    /// <summary>The run's month sums per site, summed by the test's own query over its allocations, by site id.</summary>
    private static async Task<List<(Guid Site, long PpaWh, long TopUpWh)>> SiteSumsAsync(
        TestDatabase database, Seeded.TenantIds tenant, Guid run, CancellationToken cancel)
    {
        await using var read = database.NewContext(tenant.Id);
        var sums = await read.Allocations.AsNoTracking()
            .Where(x => x.SettlementRunId == run)
            .GroupBy(x => x.SiteId)
            .Select(g => new { Site = g.Key, PpaWh = g.Sum(x => x.PpaWh), TopUpWh = g.Sum(x => x.TopUpWh) })
            .ToListAsync(cancel);
        return sums.Select(s => (s.Site, s.PpaWh, s.TopUpWh)).Order().ToList();
    }
}
