using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PpaSettlement.Data;
using PpaSettlement.IntegrationTests.Fixtures;

namespace PpaSettlement.IntegrationTests.PinnedRuns;

/// <summary>
/// SPEC.md section 10, "One pinned run per chain": for each tenant, the seed job's full chain on the shared database,
/// its outputs compared with the values pinned in <c>pinned-runs.json</c> beside these tests. Per tenant the file holds
/// its two runs, in the order they were written, each site's month totals (consumption, PPA and top-up Wh) and the
/// surplus; and its two invoices, by number, every line (site code, kind, Wh, unit price, tax rate, amount), every tax
/// line and the total. The values were recorded once from the code: a pinned run is a regression pin, not an anchor. A
/// pinned value is changed only in a pull request that says why the numbers moved.
/// </summary>
[Trait("Kind", "pinned-run")]
[Collection(SqlServerCollection.Name)]
public sealed class PinnedRunTests(SqlServerFixture sql)
{
    /// <summary>The pinned file, copied beside the test assembly.</summary>
    private static readonly string PinnedFile = Path.Combine(AppContext.BaseDirectory, "PinnedRuns", "pinned-runs.json");

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    [Fact]
    public Task PinnedRunTenantA() => AssertPinnedAsync("tenant-a");

    [Fact]
    public Task PinnedRunTenantB() => AssertPinnedAsync("tenant-b");

    /// <summary>
    /// Every value pinned for the tenant equals the one read from the shared database, and the database holds no value
    /// the file lacks. A difference is named by its path in the file, with both values; the message ends with the
    /// tenant's values as read, in the file's shape.
    /// </summary>
    private async Task AssertPinnedAsync(string key)
    {
        var cancel = TestContext.Current.CancellationToken;
        var pinned = JsonNode.Parse(await File.ReadAllTextAsync(PinnedFile, cancel))?[key]
            ?? throw new InvalidOperationException($"{PinnedFile} holds no values for {key}");
        var read = await ReadAsync(key, cancel);

        var expected = Flatten(pinned, key);
        var actual = Flatten(read, key);
        var differences = expected.Keys.Union(actual.Keys).Order(StringComparer.Ordinal)
            .Where(path => !expected.TryGetValue(path, out var e) || !actual.TryGetValue(path, out var a) || !e.Equals(a))
            .Select(path => $"{path}: pinned {Shown(expected, path)}, read {Shown(actual, path)}")
            .ToList();
        Assert.True(differences.Count == 0,
            $"{differences.Count} value(s) of {key} differ from {Path.GetFileName(PinnedFile)}:\n"
            + string.Join("\n", differences) + $"\nThe values read:\n{read.ToJsonString(Indented)}");
    }

    /// <summary>The tenant's chain as the shared database holds it, read by this test's own queries, in the file's shape.</summary>
    private async Task<JsonObject> ReadAsync(string key, CancellationToken cancel)
    {
        Guid tenant;
        await using (var lookup = sql.Seeded.NewContext())
        {
            tenant = await lookup.Tenants.Where(t => t.Key == key).Select(t => t.Id).SingleAsync(cancel);
        }
        await using var context = sql.Seeded.NewContext(tenant);
        var codes = await context.Sites.ToDictionaryAsync(s => s.Id, s => s.Code, cancel);

        var runs = new JsonArray();
        foreach (var run in await context.SettlementRuns.OrderBy(r => r.CreatedAtUtc).ToListAsync(cancel))
        {
            var totals = await context.Allocations.Where(a => a.SettlementRunId == run.Id)
                .GroupBy(a => a.SiteId)
                .Select(g => new
                {
                    SiteId = g.Key,
                    ConsumptionWh = g.Sum(a => a.ConsumptionWh),
                    PpaWh = g.Sum(a => a.PpaWh),
                    TopUpWh = g.Sum(a => a.TopUpWh),
                })
                .ToListAsync(cancel);
            var sites = new JsonObject();
            foreach (var site in totals.OrderBy(t => codes[t.SiteId], StringComparer.Ordinal))
            {
                sites[codes[site.SiteId]] = new JsonObject
                {
                    ["consumptionWh"] = site.ConsumptionWh,
                    ["ppaWh"] = site.PpaWh,
                    ["topUpWh"] = site.TopUpWh,
                };
            }
            runs.Add(new JsonObject { ["sites"] = sites, ["surplusWh"] = run.SurplusWh });
        }

        var invoices = new JsonArray();
        foreach (var invoice in await context.Invoices.OrderBy(i => i.Number).ToListAsync(cancel))
        {
            var lines = (await context.InvoiceLines.Where(l => l.InvoiceId == invoice.Id).ToListAsync(cancel))
                .OrderBy(l => codes[l.SiteId], StringComparer.Ordinal).ThenBy(l => l.Kind)
                .Select(l => (JsonNode)new JsonObject
                {
                    ["site"] = codes[l.SiteId],
                    ["kind"] = l.Kind.ToString(),
                    ["energyWh"] = l.EnergyWh,
                    ["unitPriceYenPerKwh"] = l.UnitPriceYenPerKwh,
                    ["taxRatePercent"] = l.TaxRatePercent,
                    ["amountYen"] = l.AmountYen,
                })
                .ToArray();
            var taxLines = (await context.InvoiceTaxLines.Where(t => t.InvoiceId == invoice.Id).ToListAsync(cancel))
                .OrderBy(t => t.TaxRatePercent)
                .Select(t => (JsonNode)new JsonObject
                {
                    ["taxRatePercent"] = t.TaxRatePercent,
                    ["taxableAmountYen"] = t.TaxableAmountYen,
                    ["taxYen"] = t.TaxYen,
                })
                .ToArray();
            invoices.Add(new JsonObject
            {
                ["number"] = invoice.Number,
                ["lines"] = new JsonArray(lines),
                ["taxLines"] = new JsonArray(taxLines),
                ["totalYen"] = invoice.TotalYen,
            });
        }

        return new JsonObject { ["runs"] = runs, ["invoices"] = invoices };
    }

    /// <summary>
    /// Every leaf of <paramref name="node"/> by its path (<c>tenant-a.invoices[1].lines[0].amountYen</c>): a number as
    /// a <see cref="decimal"/>, so 18.4 and 18.4000 are one value; anything else as its JSON text.
    /// </summary>
    private static Dictionary<string, object> Flatten(JsonNode node, string path)
    {
        var leaves = new Dictionary<string, object>(StringComparer.Ordinal);
        Walk(node, path);
        return leaves;

        void Walk(JsonNode? current, string at)
        {
            switch (current)
            {
                case JsonObject obj:
                    foreach (var (name, child) in obj)
                    {
                        Walk(child, $"{at}.{name}");
                    }
                    break;
                case JsonArray array:
                    leaves[$"{at}.length"] = (decimal)array.Count;
                    for (var i = 0; i < array.Count; i++)
                    {
                        Walk(array[i], $"{at}[{i}]");
                    }
                    break;
                case JsonValue value when value.GetValueKind() == JsonValueKind.Number:
                    leaves[at] = decimal.Parse(value.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture);
                    break;
                default:
                    leaves[at] = current?.ToJsonString() ?? "null";
                    break;
            }
        }
    }

    private static string Shown(Dictionary<string, object> leaves, string path) =>
        leaves.TryGetValue(path, out var value)
            ? Convert.ToString(value, CultureInfo.InvariantCulture) ?? "null"
            : "(none)";
}
