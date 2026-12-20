using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PpaSettlement.Api.Infrastructure.Pipeline;
using PpaSettlement.Data.Commands;
using PpaSettlement.Data.Entities;
using PpaSettlement.Data.Seeding;
using PpaSettlement.IntegrationTests.Commands;
using PpaSettlement.IntegrationTests.Fixtures;
using PpaSettlement.Testing;

namespace PpaSettlement.IntegrationTests.Isolation;

/// <summary>
/// Rules T1 and T2 across the whole seeded chain of both tenants: each tenant's data routes and commands, given every
/// id of the other tenant, answer as for an id that does not exist, no answer of one tenant holds an id of the other,
/// and no row changes.
/// </summary>
[Trait("Kind", "isolation")]
[Collection(SqlServerCollection.Name)]
public sealed class CrossTenantLeakTests(SqlServerFixture sql, ITestOutputHelper output)
{
    /// <summary>The half-hour the reading commands name; they are refused before any reading is written.</summary>
    private static readonly DateTime Interval = new(2026, 11, 10, 3, 0, 0, DateTimeKind.Utc);

    private static readonly string Month = ReferenceDataSeed.BillingMonth.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    /// <summary>The documentation ranges (RFC 5737), from which each block of requests takes its address.</summary>
    private static readonly string[] Ranges = ["203.0.113", "198.51.100", "192.0.2"];

    /// <summary>
    /// SPEC.md T1 and T2, both ways, on a database of its own holding the seed job's whole chain (both tenants'
    /// reference data, readings, runs, invoices and approvals). The other tenant's ids are read from the tables with
    /// plain SQL, past the filter.
    /// <list type="bullet">
    /// <item><c>GET /t/{key}/customers</c> lists exactly the route tenant's customers.</item>
    /// <item>The three routes that take an id in their path, each given every customer, invoice and run id of the other
    /// tenant, answer 404 with the problem body the same route answers for a new random id, that id aside.</item>
    /// <item>Every 200 answer of the route tenant's own chain (its customers, its month's invoices, each invoice, each
    /// run) holds none of the other tenant's ids, its own tenant id included, searched as text.</item>
    /// <item>Each of the four commands, sent for the route tenant with each of the other tenant's ids of the kind it
    /// takes, answers <c>NotFound</c> naming the record and the id.</item>
    /// <item>No table changes over all of it.</item>
    /// </list>
    /// Rule R5 limits each client address to 30 data requests a minute, so each block of 30 requests is sent from a new
    /// address on the request's connection; a 429 is a failure, naming the request. The counts are written to the
    /// test's output.
    /// </summary>
    [Fact]
    public async Task CrossTenantLeak()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.ChainSeededAsync(sql, "leak", cancel);
        Dictionary<string, Guid> keys;
        await using (var context = database.NewContext())
        {
            keys = await context.Tenants.ToDictionaryAsync(t => t.Key, t => t.Id, cancel);
        }
        Assert.Equal(["tenant-a", "tenant-b"], keys.Keys.Order(StringComparer.Ordinal));
        var tenants = new Dictionary<string, Owned>(StringComparer.Ordinal);
        foreach (var (key, id) in keys)
        {
            var owned = new Owned(key, id, await database.TenantRowIdsAsync(id, cancel));
            // The chain is whole, so no case below passes for want of an id to send.
            Assert.All(
                new[] { typeof(Customer), typeof(Plant), typeof(Site), typeof(SettlementRun), typeof(Invoice) },
                record => Assert.NotEmpty(owned.Of(record)));
            tenants[key] = owned;
        }
        var directions = new[] { (tenants["tenant-a"], tenants["tenant-b"]), (tenants["tenant-b"], tenants["tenant-a"]) };
        var wrong = new List<string>();
        var before = await database.TableStatesAsync(cancel);

        await using (var host = new SeededHost(database.ConnectionString))
        {
            var sent = 0;
            var handler = host.Server.CreateHandler(context =>
                context.Connection.RemoteIpAddress = Address(Interlocked.Increment(ref sent) - 1));
            using var client = new HttpClient(handler) { BaseAddress = host.Server.BaseAddress };
            foreach (var (self, other) in directions)
            {
                await RoutesAsync(client, self, other, wrong, cancel);
            }
            output.WriteLine($"Data requests sent in all: {sent}, from {(sent + ClientAddressLimit.PermitLimit - 1) / ClientAddressLimit.PermitLimit} addresses of {ClientAddressLimit.PermitLimit} requests or fewer each");
        }

        await using (var commands = new CommandHost(database))
        {
            foreach (var (self, other) in directions)
            {
                await CommandsAsync(commands, self, other, wrong, cancel);
            }
        }

        var after = await database.TableStatesAsync(cancel);
        wrong.AddRange(before.Keys.Where(t => before[t] != after[t]).Select(t => $"table {t} changed: {before[t]} -> {after[t]}"));
        Assert.True(wrong.Count == 0,
            "Answers that read or reveal the other tenant's rows, or changed one:" + Environment.NewLine + string.Join(Environment.NewLine, wrong));
    }

    /// <summary>The routes for <paramref name="self"/>'s key, given <paramref name="other"/>'s ids.</summary>
    private async Task RoutesAsync(HttpClient client, Owned self, Owned other, List<string> wrong, CancellationToken cancel)
    {
        var direction = $"{self.Key} with {other.Key}'s ids";
        var searched = other.All;
        var answers = 0;

        // The route tenant's own answers, each searched for the other tenant's ids.
        async Task<string?> OwnAsync(string path)
        {
            using var response = await GetAsync(client, path, wrong, cancel);
            var body = await response.Content.ReadAsStringAsync(cancel);
            answers++;
            if (response.StatusCode != HttpStatusCode.OK)
            {
                wrong.Add($"GET {path}: {(int)response.StatusCode}, expected 200 for {self.Key}'s own record");
                return null;
            }
            wrong.AddRange(searched
                .Where(id => body.Contains(id.ToString(), StringComparison.OrdinalIgnoreCase))
                .Select(id => $"GET {path}: the answer holds {other.Key}'s id {id}"));
            return body;
        }

        var customers = $"/t/{self.Key}/customers";
        if (await OwnAsync(customers) is { } list)
        {
            using var json = JsonDocument.Parse(list);
            var listed = json.RootElement.EnumerateArray().Select(c => c.GetProperty("id").GetGuid()).Order().ToList();
            if (!listed.SequenceEqual(self.Of(typeof(Customer)).Order()))
            {
                wrong.Add($"GET {customers}: lists {string.Join(", ", listed)}, not {self.Key}'s customers");
            }
        }
        output.WriteLine($"{direction}: GET /t/{{key}}/customers: 1 request, {self.Key}'s own list");

        // Each id the routes take in their path, whatever record it is, on each of the three routes.
        var probes = other.Of(typeof(Customer)).Concat(other.Of(typeof(Invoice))).Concat(other.Of(typeof(SettlementRun))).ToList();
        var routes = new (string Pattern, string Record, IReadOnlyList<Guid> Own)[]
        {
            ("customers/{0}/invoices?month=" + Month, nameof(Customer), self.Of(typeof(Customer))),
            ("invoices/{0}", nameof(Invoice), self.Of(typeof(Invoice))),
            ("runs/{0}", nameof(SettlementRun), self.Of(typeof(SettlementRun))),
        };
        foreach (var (pattern, record, own) in routes)
        {
            string Path(Guid id) => $"/t/{self.Key}/" + string.Format(CultureInfo.InvariantCulture, pattern, id);

            var random = Guid.NewGuid();
            var expected = await NotFoundAsync(client, Path(random), record, random, wrong, cancel);
            foreach (var id in probes)
            {
                var answered = await NotFoundAsync(client, Path(id), record, id, wrong, cancel);
                if (expected is not null && answered is not null && answered != expected)
                {
                    wrong.Add($"GET {Path(id)}: answers{Environment.NewLine}  {answered}{Environment.NewLine}where a random id answers{Environment.NewLine}  {expected}");
                }
            }
            foreach (var id in own)
            {
                await OwnAsync(Path(id));
            }
            output.WriteLine($"{direction}: GET /t/{{key}}/{pattern.Replace("{0}", "{id}", StringComparison.Ordinal)}: {probes.Count + 1 + own.Count} requests, {probes.Count} with {other.Key}'s ids ({other.Of(typeof(Customer)).Count} customer, {other.Of(typeof(Invoice)).Count} invoice, {other.Of(typeof(SettlementRun)).Count} run), 1 with a random id, {own.Count} with {self.Key}'s own");
        }

        var byRecord = string.Join(", ", other.Ids.Where(r => r.Value.Count > 0).OrderBy(r => r.Key.Name, StringComparer.Ordinal).Select(r => $"{r.Key.Name} {r.Value.Count}"));
        output.WriteLine($"{direction}: {other.Key}'s ids searched in each of {self.Key}'s {answers} own 200 answers: {searched.Count - 1} record ids ({byRecord})");
        output.WriteLine($"{direction}: {other.Key}'s tenant id searched in the same answers: 1");
    }

    /// <summary>
    /// A GET of <paramref name="path"/> expected to be the missing record's 404 naming <paramref name="id"/>: the body,
    /// comparable with another id's (<see cref="MissingRecordProblem.Comparable"/>), or null after noting what differs.
    /// </summary>
    private static async Task<string?> NotFoundAsync(
        HttpClient client, string path, string record, Guid id, List<string> wrong, CancellationToken cancel)
    {
        using var response = await GetAsync(client, path, wrong, cancel);
        var body = await response.Content.ReadAsStringAsync(cancel);
        var detail = $"No {record} has the id {id}.";
        if (response.StatusCode != HttpStatusCode.NotFound
            || response.Content.Headers.ContentType?.MediaType != MissingRecordProblem.ContentType)
        {
            wrong.Add($"GET {path}: {(int)response.StatusCode} {response.Content.Headers.ContentType?.MediaType}, expected 404 {MissingRecordProblem.ContentType}");
            return null;
        }
        using var json = JsonDocument.Parse(body);
        var root = json.RootElement;
        if (root.GetProperty("status").GetInt32() != 404
            || root.GetProperty("type").GetString() != MissingRecordProblem.Type
            || root.GetProperty("title").GetString() != MissingRecordProblem.Title
            || root.GetProperty("detail").GetString() != detail)
        {
            wrong.Add($"GET {path}: answers {body}, expected the missing record's body with the detail \"{detail}\"");
            return null;
        }
        return MissingRecordProblem.Comparable(body, id.ToString());
    }

    /// <summary>A GET of <paramref name="path"/>; a 429 is noted, naming the request.</summary>
    private static async Task<HttpResponseMessage> GetAsync(
        HttpClient client, string path, List<string> wrong, CancellationToken cancel)
    {
        var response = await client.GetAsync(path, cancel);
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            wrong.Add($"GET {path}: 429, refused by the per-address limit, so its answer was never read");
        }
        return response;
    }

    /// <summary>The four commands for <paramref name="self"/>, each given <paramref name="other"/>'s ids of its kind.</summary>
    private async Task CommandsAsync(CommandHost host, Owned self, Owned other, List<string> wrong, CancellationToken cancel)
    {
        var direction = $"{self.Key} with {other.Key}'s ids";
        var cases = new List<(string Command, ISettlementCommand Send, string Record, Guid Id)>();
        cases.AddRange(other.Of(typeof(Plant)).Select(id => ("ReadingCommand", (ISettlementCommand)Reading(self.Id, ReadingSource.Plant, id), nameof(Plant), id)));
        cases.AddRange(other.Of(typeof(Site)).Select(id => ("ReadingCommand", (ISettlementCommand)Reading(self.Id, ReadingSource.Site, id), nameof(Site), id)));
        cases.AddRange(other.Of(typeof(Customer)).Select(id => ("SettlementCommand", (ISettlementCommand)new SettlementCommand(self.Id, id, ReferenceDataSeed.BillingMonth), nameof(Customer), id)));
        cases.AddRange(other.Of(typeof(SettlementRun)).Select(id => ("InvoicingCommand", (ISettlementCommand)new InvoicingCommand(self.Id, id), nameof(SettlementRun), id)));
        cases.AddRange(other.Of(typeof(Invoice)).Select(id => ("ApprovalCommand", (ISettlementCommand)new ApprovalCommand(self.Id, id, "Approver (synthetic)"), nameof(Invoice), id)));

        foreach (var (command, send, record, id) in cases)
        {
            var expected = CommandError.NotFound(record, id);
            try
            {
                var error = (await host.SendAsync(send, cancel)).Error;
                if (error?.Code != CommandErrorCode.NotFound || error.Message != expected.Message)
                {
                    wrong.Add($"{command} for {self.Key} with {other.Key}'s {record} {id}: {error?.ToString() ?? "success"}, expected NotFound \"{expected.Message}\"");
                }
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                wrong.Add($"{command} for {self.Key} with {other.Key}'s {record} {id}: threw {e.GetType().Name} ({e.Message}), expected NotFound \"{expected.Message}\"");
            }
        }

        foreach (var group in cases.GroupBy(c => c.Command))
        {
            var records = string.Join(", ", group.GroupBy(c => c.Record).Select(r => $"{r.Count()} {r.Key}"));
            output.WriteLine($"{direction}: {group.Key}: {group.Count()} commands ({records})");
        }
    }

    private static ReadingCommand Reading(Guid tenant, ReadingSource source, Guid id) =>
        new(tenant, [new ReadingValue(source, id, Interval, 1)]);

    /// <summary>The address of the <paramref name="n"/>th request, from 0: a new one for each block of 30.</summary>
    private static IPAddress Address(int n)
    {
        var block = n / ClientAddressLimit.PermitLimit;
        return IPAddress.Parse($"{Ranges[block / 254 % Ranges.Length]}.{block % 254 + 1}");
    }

    /// <summary>A tenant's key, its id, and the ids of the rows it owns, by record.</summary>
    private sealed record Owned(string Key, Guid Id, Dictionary<Type, List<Guid>> Ids)
    {
        public IReadOnlyList<Guid> Of(Type record) => Ids.TryGetValue(record, out var ids) ? ids : [];

        /// <summary>Every id the tenant owns, its own tenant id included.</summary>
        public IReadOnlyList<Guid> All { get; } = [.. Ids.Values.SelectMany(ids => ids), Id];
    }
}
