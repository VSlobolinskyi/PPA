using Microsoft.EntityFrameworkCore;
using PpaSettlement.Core.Time;
using PpaSettlement.Data.Commands;
using PpaSettlement.Data.Seeding;
using PpaSettlement.IntegrationTests.Fixtures;

namespace PpaSettlement.IntegrationTests.Commands;

/// <summary>
/// A tenant's month of readings written through the reading command, for the tests that settle it: the seeded billing
/// month, November 2026, and the tenant's sites by code.
/// </summary>
public static class MonthOfReadings
{
    /// <summary>The billing month the seed job writes ratios for.</summary>
    public static readonly BillingMonth November = BillingMonth.FromFirstDay(ReferenceDataSeed.BillingMonth);

    /// <summary>
    /// Writes the tenant's whole month through the reading command: the plant's value and each site's (S01, S02, S03,
    /// in that order) in every half-hour of November, but for the values <paramref name="leaveOut"/> picks.
    /// </summary>
    public static async Task WriteMonthAsync(CommandHost host, Seeded.TenantIds tenant, Dictionary<string, Guid> sites,
        long plantWh, long[] siteWh, CancellationToken cancel, Func<ReadingValue, bool>? leaveOut = null)
    {
        var codes = sites.Keys.Order(StringComparer.Ordinal).ToList();
        Assert.Equal(siteWh.Length, codes.Count);
        var values = November.HalfHours()
            .SelectMany(start => codes.Select((code, i) => new ReadingValue(ReadingSource.Site, sites[code], start, siteWh[i]))
                .Prepend(new ReadingValue(ReadingSource.Plant, tenant.Plant, start, plantWh)))
            .Where(v => leaveOut is null || !leaveOut(v))
            .ToList();
        var written = await host.SendAsync(new ReadingCommand(tenant.Id, values), cancel);
        Assert.True(written.Succeeded, written.ToString());
        Assert.Equal(values.Count, written.Value);
    }

    /// <summary>
    /// The tenant's November written through the reading command (the plant 1,000 Wh and the sites 400, 700 and 200 Wh
    /// in every half-hour), settled and invoiced into a draft, through the commands; the run's and the draft's ids.
    /// </summary>
    public static async Task<(Guid Run, Guid Invoice)> DraftAsync(
        TestDatabase database, Seeded.TenantIds tenant, CancellationToken cancel)
    {
        await using var host = new CommandHost(database);
        await WriteMonthAsync(host, tenant, await SitesAsync(database, tenant.Id, cancel), 1_000, [400, 700, 200], cancel);
        var run = await host.SendAsync(new SettlementCommand(tenant.Id, tenant.Customer, November.FirstDay), cancel);
        Assert.True(run.Succeeded, run.ToString());
        var invoice = await host.SendAsync(new InvoicingCommand(tenant.Id, run.Value), cancel);
        Assert.True(invoice.Succeeded, invoice.ToString());
        return (run.Value, invoice.Value);
    }

    /// <summary>The tenant's November drafted (<see cref="DraftAsync"/>) and issued through the approval command.</summary>
    public static async Task<(Guid Run, Guid Invoice)> IssuedAsync(
        TestDatabase database, Seeded.TenantIds tenant, CancellationToken cancel)
    {
        var draft = await DraftAsync(database, tenant, cancel);
        await using var host = new CommandHost(database);
        var approved = await host.SendAsync(new ApprovalCommand(tenant.Id, draft.Invoice, "Approver A (synthetic)"), cancel);
        Assert.True(approved.Succeeded, approved.ToString());
        return draft;
    }

    /// <summary>The tenant's sites, by code.</summary>
    public static async Task<Dictionary<string, Guid>> SitesAsync(TestDatabase database, Guid tenant, CancellationToken cancel)
    {
        await using var context = database.NewContext(tenant);
        return await context.Sites.ToDictionaryAsync(s => s.Code, s => s.Id, StringComparer.Ordinal, cancel);
    }
}
