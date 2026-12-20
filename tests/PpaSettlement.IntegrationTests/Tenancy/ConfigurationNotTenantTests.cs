using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PpaSettlement.Data.Queries;
using PpaSettlement.Data.Resilience;
using PpaSettlement.Data.Seeding;
using PpaSettlement.IntegrationTests.Commands;
using PpaSettlement.IntegrationTests.Fixtures;

namespace PpaSettlement.IntegrationTests.Tenancy;

[Trait("Kind", "integration")]
[Collection(SqlServerCollection.Name)]
public sealed class ConfigurationNotTenantTests(SqlServerFixture sql, ITestOutputHelper output)
{
    /// <summary>The scenario's name, the prefix of every code it writes.</summary>
    private const string Scenario = "t3";

    /// <summary>
    /// SPEC.md rule T3: on a database holding the seed's whole chain, the configuration of the seeded tenant
    /// <paramref name="configuration"/> is loaded under the tenant <paramref name="under"/> as the scenario <c>t3</c>,
    /// and its chain settles and invoices to the values the seeded tenant's own chain holds. Per run (the month's,
    /// then the correction's, by the order they were written): each site's month totals (consumption, PPA and top-up
    /// Wh), the site matched by its seeded code, and the run's surplus. Per invoice (matched by its run): each line by
    /// site and kind, its Wh, unit price, tax rate and amount; each tax line by rate, its taxable amount and tax; and
    /// the total. Not compared: ids, codes, invoice numbers (which name the tenant by design) and times. Each side is
    /// read through a context set to its tenant, through the filter, as the routes read. Every pair and the counts
    /// compared are written to the test's output.
    /// </summary>
    [Theory]
    [InlineData("tenant-a", "tenant-b")]
    [InlineData("tenant-b", "tenant-a")]
    public async Task ConfigurationNotTenantDecidesResult(string under, string configuration)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.ChainSeededAsync(sql, "config_not_tenant", cancel);
        var target = Seeded.Tenant(under);
        var source = Seeded.Tenant(configuration);
        ReferenceData written;
        await using (var host = new CommandHost(database, RetryPolicy.Seed))
        {
            written = await ScenarioLoader.LoadAsync(host.Scopes, target.Id, source.Key, Scenario, cancel);
        }

        var seeded = await ReadChainAsync(database, source.Id, source.Customer, prefix: "", cancel);
        var loaded = await ReadChainAsync(database, target.Id, Assert.Single(written.Customers).Id, $"{Scenario}-", cancel);

        output.WriteLine($"{configuration}'s configuration under {under} as {Scenario}, against {configuration}'s seeded chain:");
        var differences = new List<string>();
        foreach (var path in seeded.Keys.Union(loaded.Keys).Order(StringComparer.Ordinal))
        {
            var expected = seeded.TryGetValue(path, out var e) ? Shown(e.Value) : "(none)";
            var actual = loaded.TryGetValue(path, out var a) ? Shown(a.Value) : "(none)";
            output.WriteLine($"  {path}: {configuration} {expected}, {Scenario} under {under} {actual}");
            if (expected != actual)
            {
                differences.Add($"{path}: {configuration} {expected}, {Scenario} under {under} {actual}");
            }
        }

        var runs = seeded.Keys.Select(p => p.Split('.')[0]).Where(p => p.StartsWith("runs", StringComparison.Ordinal)).Distinct().Count();
        var invoices = seeded.Keys.Select(p => p.Split('.')[0]).Where(p => p.StartsWith("invoices", StringComparison.Ordinal)).Distinct().Count();
        var lines = seeded.Values.Where(v => v.Kind == ValueKind.Line).Select(v => v.Owner).Distinct().Count();
        var taxLines = seeded.Values.Where(v => v.Kind == ValueKind.TaxLine).Select(v => v.Owner).Distinct().Count();
        output.WriteLine($"Compared {seeded.Count} values of {configuration}'s seeded chain:");
        output.WriteLine($"  runs: {runs}, matched by the order they were written");
        output.WriteLine($"  site month totals: {Count(seeded, ValueKind.SiteTotal)} (each run's sites x consumption, PPA and top-up Wh)");
        output.WriteLine($"  surpluses: {Count(seeded, ValueKind.Surplus)} (one per run)");
        output.WriteLine($"  invoices: {invoices}, matched by their run");
        output.WriteLine($"  invoice lines: {lines}, matched by site and kind; their values: {Count(seeded, ValueKind.Line)} (each line's Wh, unit price, tax rate and amount)");
        output.WriteLine($"  tax lines: {taxLines}, matched by rate; their values: {Count(seeded, ValueKind.TaxLine)} (each tax line's taxable amount and tax)");
        output.WriteLine($"  invoice totals: {Count(seeded, ValueKind.Total)} (one per invoice)");
        output.WriteLine($"Differences: {differences.Count}");

        Assert.Equal(2, runs);
        Assert.Equal(2, invoices);
        Assert.True(differences.Count == 0,
            $"{differences.Count} value(s) of {Scenario} under {under} differ from {configuration}'s seeded chain:\n"
            + string.Join("\n", differences));
    }

    private enum ValueKind
    {
        SiteTotal,
        Surplus,
        Line,
        TaxLine,
        Total,
    }

    /// <summary>A value compared: its kind, the line or tax line it belongs to (its path's parent), and the value.</summary>
    private sealed record Compared(ValueKind Kind, string Owner, decimal Value);

    private static int Count(Dictionary<string, Compared> values, ValueKind kind) => values.Values.Count(v => v.Kind == kind);

    private static string Shown(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// The customer's chain under <paramref name="tenant"/>, every value compared by its path: runs by the order they
    /// were written (<c>runs[0]</c>), each site by its code with <paramref name="prefix"/> removed; invoices by their
    /// run's position (<c>invoices[run 0]</c>), lines by site and kind, tax lines by rate.
    /// </summary>
    private static async Task<Dictionary<string, Compared>> ReadChainAsync(
        TestDatabase database, Guid tenant, Guid customer, string prefix, CancellationToken cancel)
    {
        await using var context = database.NewContext(tenant);
        var values = new Dictionary<string, Compared>(StringComparer.Ordinal);
        var codes = await context.Sites.ToDictionaryAsync(s => s.Id, s => s.Code, cancel);

        var runs = await context.SettlementRuns.Where(r => r.CustomerId == customer).OrderBy(r => r.CreatedAtUtc)
            .ToListAsync(cancel);
        for (var i = 0; i < runs.Count; i++)
        {
            foreach (var site in await context.RunSiteSumsAsync(runs[i].Id, cancel))
            {
                var at = $"runs[{i}].sites.{SeededCode(site.Code, prefix)}";
                values[$"{at}.consumptionWh"] = new(ValueKind.SiteTotal, at, site.ConsumptionWh);
                values[$"{at}.ppaWh"] = new(ValueKind.SiteTotal, at, site.PpaWh);
                values[$"{at}.topUpWh"] = new(ValueKind.SiteTotal, at, site.TopUpWh);
            }
            values[$"runs[{i}].surplusWh"] = new(ValueKind.Surplus, $"runs[{i}]", runs[i].SurplusWh);
        }

        var runIndex = runs.Select((r, i) => (r.Id, i)).ToDictionary(r => r.Id, r => r.i);
        foreach (var invoice in await context.Invoices.Where(i => i.CustomerId == customer).ToListAsync(cancel))
        {
            Assert.True(runIndex.TryGetValue(invoice.SettlementRunId, out var run),
                $"the invoice {invoice.Number} prices a run not of its customer's chain");
            var at = $"invoices[run {run}]";
            foreach (var line in await context.InvoiceLines.Where(l => l.InvoiceId == invoice.Id).ToListAsync(cancel))
            {
                var owner = $"{at}.lines[{SeededCode(codes[line.SiteId], prefix)} {line.Kind}]";
                values[$"{owner}.energyWh"] = new(ValueKind.Line, owner, line.EnergyWh);
                values[$"{owner}.unitPriceYenPerKwh"] = new(ValueKind.Line, owner, line.UnitPriceYenPerKwh);
                values[$"{owner}.taxRatePercent"] = new(ValueKind.Line, owner, line.TaxRatePercent);
                values[$"{owner}.amountYen"] = new(ValueKind.Line, owner, line.AmountYen);
            }
            foreach (var tax in await context.InvoiceTaxLines.Where(t => t.InvoiceId == invoice.Id).ToListAsync(cancel))
            {
                var owner = $"{at}.taxLines[{tax.TaxRatePercent.ToString(CultureInfo.InvariantCulture)}%]";
                values[$"{owner}.taxableAmountYen"] = new(ValueKind.TaxLine, owner, tax.TaxableAmountYen);
                values[$"{owner}.taxYen"] = new(ValueKind.TaxLine, owner, tax.TaxYen);
            }
            values[$"{at}.totalYen"] = new(ValueKind.Total, at, invoice.TotalYen);
        }
        return values;
    }

    /// <summary>The site's seeded code: its code with the scenario's prefix removed, which every scenario code has.</summary>
    private static string SeededCode(string code, string prefix)
    {
        Assert.StartsWith(prefix, code, StringComparison.Ordinal);
        return code[prefix.Length..];
    }
}
