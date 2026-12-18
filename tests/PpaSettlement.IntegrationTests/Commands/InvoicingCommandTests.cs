using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using PpaSettlement.Core;
using PpaSettlement.Data;
using PpaSettlement.Data.Commands;
using PpaSettlement.Data.Resilience;
using static PpaSettlement.IntegrationTests.Commands.MonthOfReadings;

namespace PpaSettlement.IntegrationTests.Commands;

/// <summary>
/// The invoicing command on a seeded database (SPEC.md section 2, <c>Invoice</c>, <c>InvoiceLine</c>,
/// <c>InvoiceTaxLine</c> and the Invoicing row; rules I1, I4, I5, I6, M1-M3): a month settled through the commands
/// and invoiced into one draft priced from its run, an older or tied run refused, the month's draft rebuilt with its
/// number, a retry and two commands at once leaving one draft, and a month with an issued invoice left to its
/// correction.
/// </summary>
[Trait("Kind", "integration")]
[Collection(SqlServerCollection.Name)]
public sealed class InvoicingCommandTests(SqlServerFixture sql)
{
    /// <summary>Three retries, 50 ms apart, well inside a 30-second budget.</summary>
    private static readonly RetryPolicy Quick = new(
        Budget: TimeSpan.FromSeconds(30),
        Delays: [TimeSpan.FromMilliseconds(50)],
        MaxRetryCount: 3,
        MinimumAttempt: TimeSpan.FromMilliseconds(100));

    /// <summary>How long a command is held for another to complete, or to reach the point it is held at.</summary>
    private static readonly TimeSpan PollTimeout = TimeSpan.FromSeconds(20);

    /// <summary>
    /// The command's query for the month's runs, and only it: of the two queries that read <c>SettlementRuns</c>,
    /// the run's own lookup selects its customer, month and instant, and this one selects each run's id first.
    /// </summary>
    private static bool IsMonthsRunsQuery(DbCommand command) =>
        command.CommandText.Contains("FROM [SettlementRuns]", StringComparison.Ordinal)
        && command.CommandText.Contains("SELECT [s].[Id], [s].[CreatedAtUtc]", StringComparison.Ordinal);

    /// <summary>The command's query for the month's invoices, the one that finds the month's draft.</summary>
    private static bool IsDraftQuery(DbCommand command) =>
        command.CommandText.Contains("FROM [Invoices]", StringComparison.Ordinal)
        && command.CommandText.Contains("[Approvals]", StringComparison.Ordinal);

    /// <summary>
    /// Rules M1-M3 from a run's allocations: each tenant's November written through the reading command with its
    /// worked example's half-hour (SPEC.md sections 9.1 and 9.2) in every one of its 1,440 half-hours, settled, then
    /// invoiced. Every expected value is a literal computed by hand: each site's month is the half-hour's share ×
    /// 1,440, each amount floor(Wh × price / 1,000) at the seed's prices (¥18.40 PPA, ¥24.85 top-up, 10% tax), the tax
    /// once on the sum.
    /// </summary>
    [Fact]
    public async Task InvoiceFromRunMatchesItsAllocations()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "inv_lines", cancel);
        var a = Seeded.Tenant("tenant-a");
        var b = Seeded.Tenant("tenant-b");
        var runA = await SettledAsync(database, a, 1_000, [400, 700, 200], cancel);
        var runB = await SettledAsync(database, b, 1_001, [600, 250, 400], cancel);
        await using var host = new CommandHost(database);

        var invoiceA = await host.SendAsync(new InvoicingCommand(a.Id, runA), cancel);
        var invoiceB = await host.SendAsync(new InvoicingCommand(b.Id, runB), cancel);

        Assert.True(invoiceA.Succeeded, invoiceA.ToString());
        Assert.True(invoiceB.Succeeded, invoiceB.ToString());
        await AssertInvoiceAsync(database, a, invoiceA.Value, runA, "tenant-a-202611-C01-1",
        [
            ("S01", LineKind.Ppa, 443_520, 8_160m),
            ("S01", LineKind.TopUp, 132_480, 3_292m),
            ("S02", LineKind.Ppa, 774_720, 14_254m),
            ("S02", LineKind.TopUp, 233_280, 5_797m),
            ("S03", LineKind.Ppa, 221_760, 4_080m),
            ("S03", LineKind.TopUp, 66_240, 1_646m),
        ], taxable: 37_229m, tax: 3_722m, total: 40_951m, cancel);
        // S02's top-up line is there at 0 Wh and ¥0 (rule M1: emitted even when its energy is 0).
        await AssertInvoiceAsync(database, b, invoiceB.Value, runB, "tenant-b-202611-C01-1",
        [
            ("S01", LineKind.Ppa, 721_440, 13_274m),
            ("S01", LineKind.TopUp, 142_560, 3_542m),
            ("S02", LineKind.Ppa, 360_000, 6_624m),
            ("S02", LineKind.TopUp, 0, 0m),
            ("S03", LineKind.Ppa, 288_000, 5_299m),
            ("S03", LineKind.TopUp, 288_000, 7_156m),
        ], taxable: 35_895m, tax: 3_589m, total: 39_484m, cancel);
    }

    /// <summary>
    /// Rule I5: the month settled twice through the command, one run after the other. Invoicing the first, which is
    /// no longer the month's latest, fails <c>StaleRun</c> naming the run and the month, and writes nothing; invoicing
    /// the second succeeds.
    /// </summary>
    [Fact]
    public async Task StaleRunRefused()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "inv_stale", cancel);
        var a = Seeded.Tenant("tenant-a");
        var first = await SettledAsync(database, a, 1_000, [400, 700, 200], cancel);
        await using var host = new CommandHost(database);
        var second = await SettleAsync(host, a, cancel);
        var before = await database.TableStatesAsync(cancel);

        var stale = await host.SendAsync(new InvoicingCommand(a.Id, first), cancel);

        Assert.Equal((CommandErrorCode?)CommandErrorCode.StaleRun, stale.Error?.Code);
        Assert.Contains(first.ToString(), stale.Error!.Message, StringComparison.Ordinal);
        Assert.Contains("2026-11", stale.Error.Message, StringComparison.Ordinal);
        Assert.Equal(before, await database.TableStatesAsync(cancel));
        var latest = await host.SendAsync(new InvoicingCommand(a.Id, second), cancel);
        Assert.True(latest.Succeeded, latest.ToString());
    }

    /// <summary>
    /// Rule I5's tie: "when two or more runs share it, none is the latest". The month settled once through the
    /// command, and a second run of the same customer and month with the first's <c>CreatedAtUtc</c> written directly
    /// as the test's own data: invoicing either run fails <c>StaleRun</c> and writes nothing.
    /// </summary>
    [Fact]
    public async Task TiedLatestRunsAreStale()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "inv_tied", cancel);
        var a = Seeded.Tenant("tenant-a");
        var settled = await SettledAsync(database, a, 1_000, [400, 700, 200], cancel);
        var tied = Guid.NewGuid();
        await using (var write = database.NewContext(a.Id))
        {
            var run = await write.SettlementRuns.AsNoTracking().SingleAsync(r => r.Id == settled, cancel);
            write.SettlementRuns.Add(new SettlementRun
            {
                Id = tied,
                TenantId = a.Id,
                CustomerId = run.CustomerId,
                BillingMonth = run.BillingMonth,
                CreatedAtUtc = run.CreatedAtUtc,
                GenerationWh = run.GenerationWh,
                SurplusWh = run.SurplusWh,
            });
            await write.SaveChangesAsync(cancel);
        }
        await using var host = new CommandHost(database);
        var before = await database.TableStatesAsync(cancel);

        foreach (var run in new[] { settled, tied })
        {
            var result = await host.SendAsync(new InvoicingCommand(a.Id, run), cancel);
            Assert.Equal((CommandErrorCode?)CommandErrorCode.StaleRun, result.Error?.Code);
        }

        Assert.Equal(before, await database.TableStatesAsync(cancel));
    }

    /// <summary>
    /// Rule I1's draft half, "at any time a customer's month has at most one draft": the month invoiced from its run,
    /// settled again, then invoiced from the newer run. The month holds exactly one invoice, for the newer run, with
    /// its 6 lines and 1 tax line, and the first draft's rows are gone.
    /// </summary>
    [Fact]
    public async Task OneDraftPerCustomerMonth()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "inv_one", cancel);
        var a = Seeded.Tenant("tenant-a");
        var first = await SettledAsync(database, a, 1_000, [400, 700, 200], cancel);
        await using var host = new CommandHost(database);
        var firstDraft = await host.SendAsync(new InvoicingCommand(a.Id, first), cancel);
        Assert.True(firstDraft.Succeeded, firstDraft.ToString());
        var second = await SettleAsync(host, a, cancel);

        var secondDraft = await host.SendAsync(new InvoicingCommand(a.Id, second), cancel);

        Assert.True(secondDraft.Succeeded, secondDraft.ToString());
        var draft = await OneDraftAsync(database, a, cancel);
        Assert.Equal(secondDraft.Value, draft.Id);
        Assert.Equal(second, draft.SettlementRunId);
        await using var read = database.NewContext(a.Id);
        Assert.False(await read.Invoices.AnyAsync(i => i.Id == firstDraft.Value, cancel));
        Assert.False(await read.InvoiceLines.AnyAsync(l => l.InvoiceId == firstDraft.Value, cancel));
        Assert.False(await read.InvoiceTaxLines.AnyAsync(t => t.InvoiceId == firstDraft.Value, cancel));
    }

    /// <summary>
    /// SPEC.md section 2, <c>Invoice.Number</c>: "a rebuilt draft keeps its n". The draft rebuilt from a newer run
    /// keeps the first draft's number, <c>tenant-a-202611-C01-1</c>; invoicing that same run again rebuilds it once
    /// more, still one draft with that number.
    /// </summary>
    [Fact]
    public async Task RebuiltDraftKeepsItsNumber()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "inv_number", cancel);
        var a = Seeded.Tenant("tenant-a");
        var first = await SettledAsync(database, a, 1_000, [400, 700, 200], cancel);
        await using var host = new CommandHost(database);
        Assert.True((await host.SendAsync(new InvoicingCommand(a.Id, first), cancel)).Succeeded);
        var second = await SettleAsync(host, a, cancel);

        var rebuilt = await host.SendAsync(new InvoicingCommand(a.Id, second), cancel);

        Assert.True(rebuilt.Succeeded, rebuilt.ToString());
        Assert.Equal("tenant-a-202611-C01-1", (await OneDraftAsync(database, a, cancel)).Number);
        var again = await host.SendAsync(new InvoicingCommand(a.Id, second), cancel);
        Assert.True(again.Succeeded, again.ToString());
        var draft = await OneDraftAsync(database, a, cancel);
        Assert.Equal("tenant-a-202611-C01-1", draft.Number);
        Assert.Equal(again.Value, draft.Id);
    }

    /// <summary>
    /// A retry after a commit whose answer was lost: the draft's commit reaches the server, then the wake-up error is
    /// thrown once in its place, and the retrying strategy runs the command again. The new attempt's view holds the
    /// first attempt's draft as the month's draft: it deletes it and writes it again with the same number. Two
    /// transactions started, the month holds one draft numbered <c>tenant-a-202611-C01-1</c>, and the id returned is
    /// that draft's.
    /// </summary>
    [Fact]
    public async Task InvoicingRetryAfterLostCommitLeavesOneDraft()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "inv_retry", cancel);
        var a = Seeded.Tenant("tenant-a");
        var run = await SettledAsync(database, a, 1_000, [400, 700, 200], cancel);
        var lost = new LosesTheFirstCommitAnswer();
        await using var host = new CommandHost(database, Quick, lost);

        var invoiced = await host.SendAsync(new InvoicingCommand(a.Id, run), cancel);

        Assert.True(invoiced.Succeeded, invoiced.ToString());
        Assert.Equal(1, lost.Lost);
        Assert.Equal(2, host.TransactionsStarted);
        var draft = await OneDraftAsync(database, a, cancel);
        Assert.Equal("tenant-a-202611-C01-1", draft.Number);
        Assert.Equal(invoiced.Value, draft.Id);
    }

    /// <summary>
    /// Two invoicing commands of one month at once leave one draft; the loser answers <c>ConcurrentWrite</c> and writes
    /// nothing. Tenant A's November is settled once (and, in the second case, invoiced once, so the month has an earlier
    /// draft). The first command is held just after its query for the month's draft, where it starts the second
    /// command, of the same run, in the background on a host and connection of its own, and waits until the second
    /// has passed the same query; then both go on. Both views begin before either writes, so one command loses
    /// whatever the timing. With no earlier draft, the loser's insert waits on the winner's key (<c>TenantId</c>,
    /// <c>Number</c>) and loses it: <c>ConcurrentWrite</c> naming the <c>Invoice</c> record. With one, the loser's
    /// delete of it conflicts with the winner's: the frame's answer to a SNAPSHOT update conflict, naming the
    /// <c>Invoice</c>, the command's own record. Either way the
    /// month holds one draft, numbered <c>tenant-a-202611-C01-1</c>, with its 6 lines and 1 tax line, and no other
    /// invoice rows; sending the loser's command again succeeds and leaves one draft with the same number. Neither
    /// host retries: neither loss is among the errors a retrying host runs again, so retrying would change nothing
    /// here, and a deadlock, which would be, shows as itself instead of being hidden by a retry. The test prints which
    /// command won.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TwoInvoicingCommandsLeaveOneDraft(bool earlierDraft)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "inv_race", cancel);
        var a = Seeded.Tenant("tenant-a");
        var run = await SettledAsync(database, a, 1_000, [400, 700, 200], cancel);
        if (earlierDraft)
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

        Assert.False(meet.TimedOut, "The second command did not reach the month's draft query while the first was held.");
        var (winner, loser, won) = first.Succeeded ? (first, secondResult, "the first") : (secondResult, first, "the second");
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"{(earlierDraft ? "An earlier draft" : "No earlier draft")}: {won} command won; the first answered {first}, "
            + $"the second {secondResult}; transactions: the first's {firstHost.TransactionsStarted}, "
            + $"the second's {secondHost.TransactionsStarted}.");
        Assert.True(winner.Succeeded, winner.ToString());
        Assert.Equal((CommandErrorCode?)CommandErrorCode.ConcurrentWrite, loser.Error?.Code);
        if (earlierDraft)
        {
            // The loser's first delete, of the draft's tax lines, meets the winner's: the SNAPSHOT update conflict's
            // message names that table, and the answer names the invoicing command's own record.
            Assert.Equal(
                "Another command's write changed what this command read after it began, and this command's write of "
                + "the Invoice record lost to it; nothing was written. Sent again, the command runs on what the other "
                + "wrote.",
                loser.Error!.Message);
        }
        else
        {
            Assert.Contains("the Invoice record", loser.Error!.Message, StringComparison.Ordinal);
        }
        Assert.Equal((1, 1), (firstHost.TransactionsStarted, secondHost.TransactionsStarted));
        var draft = await OneDraftAsync(database, a, cancel);
        Assert.Equal(winner.Value, draft.Id);
        Assert.Equal("tenant-a-202611-C01-1", draft.Number);

        await using var again = new CommandHost(database);
        var resent = await again.SendAsync(new InvoicingCommand(a.Id, run), cancel);
        Assert.True(resent.Succeeded, resent.ToString());
        var rebuilt = await OneDraftAsync(database, a, cancel);
        Assert.Equal(resent.Value, rebuilt.Id);
        Assert.Equal("tenant-a-202611-C01-1", rebuilt.Number);
    }

    /// <summary>
    /// A settlement of the same customer and month committed while the invoicing command reads is not seen, and does
    /// not wait. Tenant A's November is settled once. The invoicing of that run starts on a retrying host; just after
    /// its query for the month's runs, once, a settlement of the same customer and month starts in the background on
    /// a retrying host and connection of its own, and the invoicing is held until that settlement has completed, under
    /// a timeout the test fails on. At SNAPSHOT the invoicing takes no read locks, so the settlement completes while
    /// it is held; the invoicing then prices the run that was latest in its view, the older one. The newer run makes
    /// that draft's run stale: invoicing the older run afterwards answers <c>StaleRun</c>, and invoicing the newer run
    /// rebuilds the draft, numbered <c>tenant-a-202611-C01-1</c>. The test prints what it saw.
    /// </summary>
    [Fact]
    public async Task NewerRunDuringInvoicingDoesNotWait()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "inv_newer", cancel);
        var a = Seeded.Tenant("tenant-a");
        var older = await SettledAsync(database, a, 1_000, [400, 700, 200], cancel);
        var session = new SessionOf();
        await using var settlements = new CommandHost(database, Quick, session);
        Task<CommandResult<Guid>>? settling = null;
        TimeSpan? completedAt = null;
        StartsAnotherCommandAfter? hold = null;
        hold = new StartsAnotherCommandAfter(
            IsMonthsRunsQuery,
            async () =>
            {
                settling = settlements.SendAsync(new SettlementCommand(a.Id, a.Customer, November.FirstDay), CancellationToken.None);
                await settling;
                completedAt = hold!.Clock.Elapsed;
            },
            session, database.ConnectionString, PollTimeout);
        await using var host = new CommandHost(database, Quick, hold);

        var invoiced = await host.SendAsync(new InvoicingCommand(a.Id, older), cancel);
        Assert.True(hold.Other is not null,
            $"The invoicing command never reached its query for the month's runs; its answer: {invoiced}");
        await hold.Other;
        Assert.True(settling is not null, $"The settlement was never sent; the invoicing command's answer: {invoiced}");
        var newer = await settling;

        TestContext.Current.TestOutputHelper?.WriteLine(
            $"The settlement during the invoicing: completed while held: {(hold.TimedOut ? "no" : "yes")}; "
            + $"seen waiting on a lock: {(hold.SeenWaiting is null ? "no" : "yes")}; start to completion "
            + $"{(completedAt is { } took ? $"{took.TotalMilliseconds:F0} ms" : "never while held")}.");
        Assert.False(hold.TimedOut, "The settlement did not complete while the invoicing was held.");
        Assert.True(invoiced.Succeeded, invoiced.ToString());
        Assert.True(newer.Succeeded, newer.ToString());
        Assert.Equal(older, (await OneDraftAsync(database, a, cancel)).SettlementRunId);
        await using var after = new CommandHost(database);
        var stale = await after.SendAsync(new InvoicingCommand(a.Id, older), cancel);
        Assert.Equal((CommandErrorCode?)CommandErrorCode.StaleRun, stale.Error?.Code);
        var rebuilt = await after.SendAsync(new InvoicingCommand(a.Id, newer.Value), cancel);
        Assert.True(rebuilt.Succeeded, rebuilt.ToString());
        var draft = await OneDraftAsync(database, a, cancel);
        Assert.Equal(newer.Value, draft.SettlementRunId);
        Assert.Equal("tenant-a-202611-C01-1", draft.Number);
    }

    /// <summary>
    /// A month with an issued invoice: a draft written by the command, then an <c>Approval</c> of it written directly
    /// as the test's own data. Invoicing the month's latest run answers <c>NotYetBuilt</c>, since correcting an issued
    /// invoice (rule I5) is not built yet, and writes nothing.
    /// </summary>
    [Fact]
    public async Task InvoicingAnIssuedMonthIsNotYetBuilt()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "inv_issued", cancel);
        var a = Seeded.Tenant("tenant-a");
        var run = await SettledAsync(database, a, 1_000, [400, 700, 200], cancel);
        await using var host = new CommandHost(database);
        var draft = await host.SendAsync(new InvoicingCommand(a.Id, run), cancel);
        Assert.True(draft.Succeeded, draft.ToString());
        await using (var write = database.NewContext(a.Id))
        {
            write.Approvals.Add(new Approval
            {
                Id = Guid.NewGuid(),
                TenantId = a.Id,
                InvoiceId = draft.Value,
                ApprovedBy = "Sample Approver (synthetic)",
                ApprovedAtUtc = new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc),
            });
            await write.SaveChangesAsync(cancel);
        }
        var before = await database.TableStatesAsync(cancel);

        var result = await host.SendAsync(new InvoicingCommand(a.Id, run), cancel);

        Assert.Equal((CommandErrorCode?)CommandErrorCode.NotYetBuilt, result.Error?.Code);
        Assert.Contains("issued invoice", result.Error!.Message, StringComparison.Ordinal);
        Assert.Equal(before, await database.TableStatesAsync(cancel));
    }

    /// <summary>The tenant's November written through the reading command and settled; the run's id.</summary>
    private static async Task<Guid> SettledAsync(
        TestDatabase database, Seeded.TenantIds tenant, long plantWh, long[] siteWh, CancellationToken cancel)
    {
        await using var host = new CommandHost(database);
        await WriteMonthAsync(host, tenant, await SitesAsync(database, tenant.Id, cancel), plantWh, siteWh, cancel);
        return await SettleAsync(host, tenant, cancel);
    }

    /// <summary>The tenant's November settled once more; the new run's id.</summary>
    private static async Task<Guid> SettleAsync(CommandHost host, Seeded.TenantIds tenant, CancellationToken cancel)
    {
        var run = await host.SendAsync(new SettlementCommand(tenant.Id, tenant.Customer, November.FirstDay), cancel);
        Assert.True(run.Succeeded, run.ToString());
        return run.Value;
    }

    /// <summary>
    /// The tenant's one invoice, after checking that the tenant has no other invoice, line or tax line than that
    /// invoice's 6 lines and 1 tax line.
    /// </summary>
    private static async Task<Invoice> OneDraftAsync(TestDatabase database, Seeded.TenantIds tenant, CancellationToken cancel)
    {
        await using var read = database.NewContext(tenant.Id);
        var invoice = Assert.Single(await read.Invoices.AsNoTracking().ToListAsync(cancel));
        Assert.False(await read.Approvals.AnyAsync(cancel));
        Assert.Equal(6, await read.InvoiceLines.CountAsync(l => l.InvoiceId == invoice.Id, cancel));
        Assert.Equal(1, await read.InvoiceTaxLines.CountAsync(t => t.InvoiceId == invoice.Id, cancel));
        Assert.Equal(6, await read.InvoiceLines.CountAsync(cancel));
        Assert.Equal(1, await read.InvoiceTaxLines.CountAsync(cancel));
        return invoice;
    }

    /// <summary>
    /// The invoice as written: its number, run, month and no correction; its lines in order (site code, then PPA before
    /// top-up), each with the contract's prices and rate and its description; its one tax line at 10%; its total.
    /// </summary>
    private static async Task AssertInvoiceAsync(TestDatabase database, Seeded.TenantIds tenant, Guid id, Guid run,
        string number, (string Site, LineKind Kind, long Wh, decimal Amount)[] lines, decimal taxable, decimal tax,
        decimal total, CancellationToken cancel)
    {
        await using var read = database.NewContext(tenant.Id);
        var invoice = await read.Invoices.AsNoTracking().SingleAsync(i => i.Id == id, cancel);
        Assert.Equal(number, invoice.Number);
        Assert.Equal(run, invoice.SettlementRunId);
        Assert.Equal(tenant.Customer, invoice.CustomerId);
        Assert.Equal(new DateOnly(2026, 11, 1), invoice.BillingMonth);
        Assert.Null(invoice.CorrectsInvoiceId);
        Assert.Equal(total, invoice.TotalYen);

        var codeOf = await read.Sites.ToDictionaryAsync(s => s.Id, s => s.Code, cancel);
        var written = (await read.InvoiceLines.AsNoTracking().Where(l => l.InvoiceId == id).ToListAsync(cancel))
            .OrderBy(l => codeOf[l.SiteId], StringComparer.Ordinal).ThenBy(l => l.Kind).ToList();
        Assert.Equal(
            lines.Select(l => (l.Site, l.Kind, l.Wh, l.Amount)).ToList(),
            written.Select(l => (codeOf[l.SiteId], l.Kind, l.EnergyWh, l.AmountYen)).ToList());
        foreach (var line in written)
        {
            var code = codeOf[line.SiteId];
            Assert.Equal(line.Kind == LineKind.Ppa ? 18.40m : 24.85m, line.UnitPriceYenPerKwh);
            Assert.Equal(10, line.TaxRatePercent);
            Assert.Equal(
                line.Kind == LineKind.Ppa
                    ? $"Electricity, PPA share, site {code}, 2026-11"
                    : $"Electricity, top-up, site {code}, 2026-11",
                line.Description);
        }

        var taxLine = Assert.Single(await read.InvoiceTaxLines.AsNoTracking().Where(t => t.InvoiceId == id).ToListAsync(cancel));
        Assert.Equal((10, taxable, tax), (taxLine.TaxRatePercent, taxLine.TaxableAmountYen, taxLine.TaxYen));
    }
}
