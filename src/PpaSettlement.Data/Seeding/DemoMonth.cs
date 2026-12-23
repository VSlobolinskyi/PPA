using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PpaSettlement.Core.Time;
using PpaSettlement.Data.Entities;
using PpaSettlement.Data.Queries;

namespace PpaSettlement.Data.Seeding;

/// <summary>The database does not hold a month the demo month's file can show; the message says why.</summary>
public sealed class DemoMonthUnavailableException(string message) : Exception(message);

/// <summary>
/// The demo month's file: the seeded month's figures that the page's front pages show, as JSON, read from a database
/// the seed job has written. The seed job's console writes it, and a pinned-run test compares the committed file,
/// <c>src/PpaSettlement.Web/src/demo/demo-month.json</c>, with this same text, character for character.
/// <para>
/// The page relies on these orders:
/// <list type="bullet">
/// <item>a tenant's <c>sites</c> by site code, ordinally: S01, S02, S03;</item>
/// <item>the invoice's <c>lines</c> by site code, ordinally, and within a site the PPA line before the top-up;</item>
/// <item><c>halfHours</c> in time order from 00:00 JST on the month's first day, so row <c>i</c>, from 0, is the
/// half-hour <c>i % 48</c> of the day <c>i / 48 + 1</c>. Each row is tenant A's plant output, its sites' consumption
/// together and the PPA energy they were allocated together; the top-up is the second less the third, the surplus the
/// first less the third.</item>
/// </list>
/// </para>
/// <para>
/// The ids of runs and invoices and the times of approvals are left out: they are new in every database, so a file
/// holding them would match no other. Energy is in whole Wh, amounts in whole yen.
/// </para>
/// </summary>
public static class DemoMonth
{
    private const string TenantA = "tenant-a";
    private const string TenantB = "tenant-b";

    /// <summary>
    /// The file's whole text, with LF line ends and one half-hour to a line. Only reads, each tenant's records under
    /// that tenant (rule T1), so it sets <paramref name="context"/>'s tenant. A database without the seed's finished
    /// chain throws <see cref="DemoMonthUnavailableException"/>.
    /// </summary>
    public static async Task<string> ReadAsync(SettlementDbContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var month = BillingMonth.FromFirstDay(ReferenceDataSeed.BillingMonth);

        var (customerA, invoice) = await CurrentInvoiceAsync(context, TenantA, month, cancellationToken);
        var sitesA = await context.RunSiteSumsAsync(invoice.SettlementRunId, cancellationToken);
        var surplusA = await SurplusAsync(context, invoice, cancellationToken);
        var halfHours = await HalfHoursAsync(context, invoice.SettlementRunId, month, cancellationToken);
        var approver = await context.Approvals.AsNoTracking()
            .Where(a => a.InvoiceId == invoice.Id).Select(a => a.ApprovedBy).SingleAsync(cancellationToken);
        var corrected = await context.Invoices.AsNoTracking()
            .SingleAsync(i => i.Id == invoice.CorrectsInvoiceId, cancellationToken);
        var codes = sitesA.ToDictionary(s => s.SiteId, s => s.Code);
        var lines = (await context.InvoiceLines.AsNoTracking()
                .Where(l => l.InvoiceId == invoice.Id).ToListAsync(cancellationToken))
            .OrderBy(l => codes[l.SiteId], StringComparer.Ordinal).ThenBy(l => l.Kind).ToList();
        // The file holds one tax rate. An invoice with a second tax line would need another shape, so it fails here.
        var taxLines = await context.InvoiceTaxLines.AsNoTracking()
            .Where(t => t.InvoiceId == invoice.Id).ToListAsync(cancellationToken);
        if (taxLines is not [var tax])
        {
            throw new DemoMonthUnavailableException(
                $"{TenantA}'s current invoice of {month} has {taxLines.Count} tax lines, and the file holds one");
        }

        var (_, invoiceB) = await CurrentInvoiceAsync(context, TenantB, month, cancellationToken);
        var sitesB = await context.RunSiteSumsAsync(invoiceB.SettlementRunId, cancellationToken);
        var surplusB = await SurplusAsync(context, invoiceB, cancellationToken);

        var text = new StringBuilder();
        Line("{");
        Line($"  \"billingMonth\": {Json(month.ToString())},");
        Line($"  \"{TenantA}\": {{");
        Line($"    \"customerId\": {Json(customerA.ToString())},");
        Line("    \"sites\": [");
        Rows(sitesA, "      ", s => $"{{ \"code\": {Json(s.Code)}, \"consumptionWh\": {Number(s.ConsumptionWh)}, "
            + $"\"ppaWh\": {Number(s.PpaWh)}, \"topUpWh\": {Number(s.TopUpWh)} }}");
        Line("    ],");
        Line($"    \"surplusWh\": {Number(surplusA)},");
        Line("    \"invoice\": {");
        Line($"      \"number\": {Json(invoice.Number)},");
        Line($"      \"approvedBy\": {Json(approver)},");
        Line("      \"lines\": [");
        Rows(lines, "        ", l => $"{{ \"siteCode\": {Json(codes[l.SiteId])}, \"kind\": {Json(l.Kind.ToString())}, "
            + $"\"energyWh\": {Number(l.EnergyWh)}, \"unitPriceYenPerKwh\": {Number(l.UnitPriceYenPerKwh)}, "
            + $"\"amountYen\": {Number(l.AmountYen)} }}");
        Line("      ],");
        Line($"      \"taxRatePercent\": {Number(tax.TaxRatePercent)},");
        Line($"      \"taxYen\": {Number(tax.TaxYen)},");
        Line($"      \"totalYen\": {Number(invoice.TotalYen)},");
        Line($"      \"corrects\": {{ \"number\": {Json(corrected.Number)}, \"totalYen\": {Number(corrected.TotalYen)} }}");
        Line("    }");
        Line("  },");
        Line($"  \"{TenantB}\": {{");
        Line("    \"sites\": [");
        Rows(sitesB, "      ", s => $"{{ \"code\": {Json(s.Code)}, \"ppaWh\": {Number(s.PpaWh)} }}");
        Line("    ],");
        Line($"    \"surplusWh\": {Number(surplusB)}");
        Line("  },");
        Line("  \"halfHours\": [");
        Rows(halfHours, "    ", h => $"[{Number(h.GenerationWh)}, {Number(h.ConsumptionWh)}, {Number(h.PpaWh)}]");
        Line("  ]");
        Line("}");
        return text.ToString();

        void Line(string line) => text.Append(line).Append('\n');

        void Rows<T>(List<T> rows, string indent, Func<T, string> row)
        {
            for (var i = 0; i < rows.Count; i++)
            {
                Line(indent + row(rows[i]) + (i < rows.Count - 1 ? "," : ""));
            }
        }
    }

    /// <summary>
    /// The seeded customer of the tenant <paramref name="key"/> and its current invoice of <paramref name="month"/>:
    /// the issued one that no other issued invoice corrects (rule I5). The seed's finished chain ends with a correction,
    /// so a current invoice that corrects no other is refused. It leaves <paramref name="context"/> on that tenant.
    /// </summary>
    private static async Task<(Guid CustomerId, Invoice Invoice)> CurrentInvoiceAsync(
        SettlementDbContext context, string key, BillingMonth month, CancellationToken cancellationToken)
    {
        var tenant = await context.Tenants.AsNoTracking().SingleOrDefaultAsync(t => t.Key == key, cancellationToken)
            ?? throw new DemoMonthUnavailableException($"the database holds no tenant {key}; run the seed job on it first");
        context.CurrentTenantId = tenant.Id;

        var customer = SeedChain.TenantRows(ReferenceDataSeed.Build(), tenant.Id).Customer.Id;
        var invoice = await context.Invoices.AsNoTracking()
                .Where(i => i.CustomerId == customer && i.BillingMonth == month.FirstDay)
                .Where(i => context.Approvals.Any(a => a.InvoiceId == i.Id))
                .Where(i => !context.Invoices.Any(c =>
                    c.CorrectsInvoiceId == i.Id && context.Approvals.Any(a => a.InvoiceId == c.Id)))
                .SingleOrDefaultAsync(cancellationToken)
            ?? throw new DemoMonthUnavailableException($"{key} has no issued invoice of {month}; its seed did not finish");
        if (invoice.CorrectsInvoiceId is null)
        {
            throw new DemoMonthUnavailableException(
                $"{key}'s current invoice of {month} corrects no other; its seed did not finish");
        }
        return (customer, invoice);
    }

    private static Task<long> SurplusAsync(
        SettlementDbContext context, Invoice invoice, CancellationToken cancellationToken) =>
        context.SettlementRuns.AsNoTracking()
            .Where(r => r.Id == invoice.SettlementRunId).Select(r => r.SurplusWh).SingleAsync(cancellationToken);

    /// <summary>The run's half-hours in time order: one for each of the month's, or it throws.</summary>
    private static async Task<List<DemoHalfHour>> HalfHoursAsync(
        SettlementDbContext context, Guid runId, BillingMonth month, CancellationToken cancellationToken)
    {
        var generation = await context.SettlementIntervals.AsNoTracking()
            .Where(i => i.SettlementRunId == runId)
            .ToDictionaryAsync(i => i.IntervalStartUtc, i => i.GenerationWh, cancellationToken);
        var sites = await context.Allocations.AsNoTracking()
            .Where(a => a.SettlementRunId == runId)
            .GroupBy(a => a.IntervalStartUtc)
            .Select(g => new { Start = g.Key, ConsumptionWh = g.Sum(a => a.ConsumptionWh), PpaWh = g.Sum(a => a.PpaWh) })
            .ToDictionaryAsync(g => g.Start, cancellationToken);
        return month.HalfHours()
            .Select(start => generation.TryGetValue(start, out var wh) && sites.TryGetValue(start, out var together)
                ? new DemoHalfHour(wh, together.ConsumptionWh, together.PpaWh)
                : throw new DemoMonthUnavailableException($"{TenantA}'s current run of {month} lacks a half-hour"))
            .ToList();
    }

    private static string Json(string value) => JsonSerializer.Serialize(value);

    /// <summary>A number as JSON on any machine, without the trailing zeros of a column's scale: 18.4000 is 18.4.</summary>
    private static string Number(decimal value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    /// <summary>One half-hour of tenant A's run: the plant's output, and its sites' consumption and PPA energy together.</summary>
    private sealed record DemoHalfHour(long GenerationWh, long ConsumptionWh, long PpaWh);
}
