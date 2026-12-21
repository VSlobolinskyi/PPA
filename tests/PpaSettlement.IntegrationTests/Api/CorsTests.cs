using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Net.Http.Headers;
using PpaSettlement.Api.Infrastructure.Pipeline;
using PpaSettlement.Data;
using PpaSettlement.Data.Resilience;
using PpaSettlement.IntegrationTests.Fixtures;
using PpaSettlement.Testing;

namespace PpaSettlement.IntegrationTests.Api;

/// <summary>
/// Rule R6 on the shared seeded database: the data routes allow a cross-origin read from the one origin
/// <c>Cors:PageOrigin</c> names, on every answer whatever its status, with <c>Retry-After</c> exposed; any other
/// origin, and a request with no <c>Origin</c>, gets no CORS header and the answer it gets without the rule; with no
/// origin set, none is allowed; a malformed origin fails the start, and an http loopback origin does in every
/// environment but Development. Each host sets the origin itself, or leaves it
/// unset. Each data route is asked for its 200, its 404s (an unknown tenant, which the exception handler writes after
/// clearing the response, and an unknown id where the route takes one), its 503 (the wake-up error injected on every
/// connect, as <c>WakeUpTests</c> injects it, under a short retry policy) and its 429 (another address past the limit).
/// </summary>
[Trait("Kind", "integration")]
[Collection(SqlServerCollection.Name)]
public sealed class CorsTests(SqlServerFixture sql)
{
    private const string PageOrigin = "https://page.example";

    /// <summary>Near misses of the page's origin: its host under a longer name, and the same host on <c>http://</c>.</summary>
    private static readonly string[] OtherOrigins = ["https://page.example.attacker.example", "http://page.example"];

    /// <summary>Three retries, 50 ms apart, so a 503 comes within a second.</summary>
    private static readonly RetryPolicy Quick = new(
        Budget: TimeSpan.FromSeconds(30),
        ConnectCap: TimeSpan.FromSeconds(8),
        Delays: [TimeSpan.FromMilliseconds(50)],
        MaxRetryCount: 3,
        MinimumAttempt: TimeSpan.FromMilliseconds(100));

    /// <summary>
    /// From the configured origin, each data route's 200, 404, 503 and 429 carries <c>Access-Control-Allow-Origin</c>
    /// equal to the value the host was given, and <c>Access-Control-Expose-Headers</c> naming <c>Retry-After</c>.
    /// </summary>
    [Fact]
    public async Task PageOriginIsAllowedOnEveryDataAnswer()
    {
        var cancel = TestContext.Current.CancellationToken;
        var routes = await RoutesAsync(cancel);
        await using var host = new CorsHost(sql.Seeded, PageOrigin);

        var answers = await host.AnswersAsync(routes, PageOrigin, "203.0.113.40", "203.0.113.41", cancel);

        Assert.Equal(
            new[] { 200, 404, 429, 503 },
            answers.Select(a => a.Status).Distinct().Order());
        Assert.All(answers, answer =>
        {
            Assert.Equal((answer.Path, answer.Expected), (answer.Path, answer.Status));
            Assert.Equal((answer.Path, PageOrigin), (answer.Path, answer.Headers[HeaderNames.AccessControlAllowOrigin].ToString()));
            var exposed = answer.Headers[HeaderNames.AccessControlExposeHeaders].ToString()
                .Split(',', StringSplitOptions.TrimEntries);
            Assert.Contains(HeaderNames.RetryAfter, exposed, StringComparer.OrdinalIgnoreCase);
        });
    }

    /// <summary>
    /// No CORS header on any data answer to another origin (each near miss of the page's), to a request with no
    /// <c>Origin</c>, or, on a host with no origin set, to the page's origin; and each of those answers has the status,
    /// the headers and the body (its trace id aside) of the same request with no <c>Origin</c> on a host with no origin
    /// set.
    /// </summary>
    [Fact]
    public async Task OtherOriginGetsNoCorsHeaders()
    {
        var cancel = TestContext.Current.CancellationToken;
        var routes = await RoutesAsync(cancel);
        await using var configured = new CorsHost(sql.Seeded, PageOrigin);
        await using var unset = new CorsHost(sql.Seeded, origin: null);

        var baseline = await unset.AnswersAsync(routes, origin: null, "203.0.113.50", "203.0.113.51", cancel);
        var rounds = new List<(string Case, IReadOnlyList<Answer> Answers)>
        {
            ("set, no Origin", await configured.AnswersAsync(routes, origin: null, "203.0.113.52", "203.0.113.53", cancel)),
            ($"set, {OtherOrigins[0]}", await configured.AnswersAsync(routes, OtherOrigins[0], "203.0.113.54", "203.0.113.55", cancel)),
            ($"set, {OtherOrigins[1]}", await configured.AnswersAsync(routes, OtherOrigins[1], "203.0.113.56", "203.0.113.57", cancel)),
            ($"unset, {PageOrigin}", await unset.AnswersAsync(routes, PageOrigin, "203.0.113.58", "203.0.113.59", cancel)),
        };

        Assert.All(baseline, answer => Assert.Equal((answer.Path, answer.Expected), (answer.Path, answer.Status)));
        Assert.Equal(new[] { 200, 404, 429, 503 }, baseline.Select(a => a.Status).Distinct().Order());
        foreach (var (@case, answers) in rounds)
        {
            Assert.Equal(baseline.Count, answers.Count);
            for (var i = 0; i < answers.Count; i++)
            {
                var (answer, expected) = (answers[i], baseline[i]);
                var at = $"{@case}: {answer.Path}";
                Assert.Equal((at, ""), (at, CorsHeaders(answer)));
                Assert.Equal((at, expected.Status), (at, answer.Status));
                Assert.Equal((at, HeaderLines(expected)), (at, HeaderLines(answer)));
                Assert.Equal((at, expected.Body), (at, answer.Body));
            }
        }
    }

    /// <summary>A blank <c>Cors:PageOrigin</c> is unset: the page's origin gets no CORS header on a data route's 200.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task BlankPageOriginAllowsNoOrigin(string blank)
    {
        var cancel = TestContext.Current.CancellationToken;
        var routes = await RoutesAsync(cancel);
        await using var host = new CorsHost(sql.Seeded, blank);

        var answer = await host.SendAsync(routes.Customers, PageOrigin, "203.0.113.60", 200, cancel);

        Assert.Equal(200, answer.Status);
        Assert.Equal("", CorsHeaders(answer));
    }

    /// <summary>
    /// A value of <c>Cors:PageOrigin</c> that is not an origin written <c>https://&lt;host&gt;</c>, lowercase, with no
    /// path, no trailing slash, no user and no default port fails the host's start, with a message naming the setting.
    /// </summary>
    [Theory]
    [InlineData("https://page.example/")]
    [InlineData("http://page.example")]
    [InlineData("*")]
    [InlineData("page.example")]
    [InlineData("https://page.example/app")]
    [InlineData("https://page.example?a=1")]
    [InlineData("https://PAGE.example")]
    [InlineData("https://page.example:443")]
    [InlineData("https://user@page.example")]
    [InlineData("https://@page.example")]
    [InlineData(" https://page.example")]
    public async Task MalformedPageOriginFailsTheStart(string malformed)
    {
        await using var host = new CorsHost(sql.Seeded, malformed);

        var thrown = Assert.ThrowsAny<Exception>(() => host.Start());

        Assert.Contains(PageOriginCors.ConfigurationKey, thrown.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// In Development, an http loopback origin with a port starts the host, and a data route's 200 to that origin names
    /// it in <c>Access-Control-Allow-Origin</c>, with <c>Retry-After</c> exposed.
    /// </summary>
    [Theory]
    [InlineData("http://127.0.0.1:5173")]
    [InlineData("http://localhost:5173")]
    [InlineData("http://[::1]:5173")]
    public async Task LoopbackPageOriginIsAllowedInDevelopment(string loopback)
    {
        var cancel = TestContext.Current.CancellationToken;
        var routes = await RoutesAsync(cancel);
        await using var host = new CorsHost(sql.Seeded, loopback, Environments.Development);

        var answer = await host.SendAsync(routes.Customers, loopback, "203.0.113.61", 200, cancel);

        Assert.Equal(200, answer.Status);
        Assert.Equal(loopback, answer.Headers[HeaderNames.AccessControlAllowOrigin].ToString());
        Assert.Equal(HeaderNames.RetryAfter, answer.Headers[HeaderNames.AccessControlExposeHeaders].ToString());
    }

    /// <summary>
    /// Outside Development, each loopback origin Development accepts fails the host's start, with a message naming the
    /// setting: the public deployment runs in Production, where rule R6 allows the page's https origin alone.
    /// </summary>
    [Theory]
    [InlineData("Production", "http://127.0.0.1:5173")]
    [InlineData("Production", "http://localhost:5173")]
    [InlineData("Production", "http://[::1]:5173")]
    [InlineData("Staging", "http://127.0.0.1:5173")]
    [InlineData("Staging", "http://localhost:5173")]
    [InlineData("Staging", "http://[::1]:5173")]
    public async Task LoopbackPageOriginFailsTheStartOutsideDevelopment(string environment, string loopback)
    {
        await using var host = new CorsHost(sql.Seeded, loopback, environment);

        var thrown = Assert.ThrowsAny<Exception>(() => host.Start());

        Assert.Contains(PageOriginCors.ConfigurationKey, thrown.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// In Development, an http origin that is not exactly a loopback one with a port fails the host's start: another
    /// host, no port, a user, a path, a trailing slash, capitals, another loopback address. The message names the
    /// setting and not the value.
    /// </summary>
    [Theory]
    [InlineData("http://page.example:5173")]
    [InlineData("http://127.0.0.1")]
    [InlineData("http://user@127.0.0.1:5173")]
    [InlineData("http://127.0.0.1:5173/app")]
    [InlineData("http://127.0.0.1:5173/")]
    [InlineData("http://LOCALHOST:5173")]
    [InlineData("http://127.0.0.2:5173")]
    public async Task NonLoopbackHttpOriginFailsTheStartInDevelopment(string refused)
    {
        await using var host = new CorsHost(sql.Seeded, refused, Environments.Development);

        var thrown = Assert.ThrowsAny<Exception>(() => host.Start());

        Assert.Contains(PageOriginCors.ConfigurationKey, thrown.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(refused, thrown.Message, StringComparison.Ordinal);
    }

    /// <summary>The data routes' paths on tenant A of the shared seed, each answering 200 there.</summary>
    private async Task<Routes> RoutesAsync(CancellationToken cancel)
    {
        Guid tenant;
        await using (var lookup = sql.Seeded.NewContext())
        {
            tenant = await lookup.Tenants.Where(t => t.Key == "tenant-a").Select(t => t.Id).SingleAsync(cancel);
        }
        await using var context = sql.Seeded.NewContext(tenant);
        var invoice = await context.Invoices.OrderBy(i => i.Number).FirstAsync(cancel);
        var month = invoice.BillingMonth.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        return new Routes(
            "/t/tenant-a/customers",
            $"/t/tenant-a/runs/{invoice.SettlementRunId}",
            $"/t/tenant-a/invoices/{invoice.Id}",
            $"/t/tenant-a/customers/{invoice.CustomerId}/invoices?month={month}");
    }

    /// <summary>The names of an answer's CORS headers, <c>Access-Control-*</c>, joined by commas: empty when it has none.</summary>
    private static string CorsHeaders(Answer answer) =>
        string.Join(", ", answer.Headers.Keys.Where(k => k.StartsWith("Access-Control-", StringComparison.OrdinalIgnoreCase)));

    /// <summary>An answer's headers as sorted <c>name: value</c> lines, joined by <c>|</c>.</summary>
    private static string HeaderLines(Answer answer) =>
        string.Join(" | ", answer.Headers.Select(h => $"{h.Key}: {h.Value}").Order(StringComparer.OrdinalIgnoreCase));

    /// <summary>The four data routes, by path: the customers, a run, an invoice, and a customer's invoices of a month.</summary>
    private sealed record Routes(string Customers, string Run, string Invoice, string CustomerInvoices)
    {
        public IEnumerable<string> All => [Customers, Run, Invoice, CustomerInvoices];

        /// <summary>Each route for a tenant no key names, then each route with an id for an unknown id.</summary>
        public IEnumerable<string> Missing =>
        [
            .. All.Select(p => p.Replace("/t/tenant-a/", "/t/no-such-tenant/", StringComparison.Ordinal)),
            .. new[] { Run, Invoice }.Select(p => p[..(p.LastIndexOf('/') + 1)] + Guid.Empty),
            "/t/tenant-a/customers/" + Guid.Empty + CustomerInvoices[CustomerInvoices.IndexOf("/invoices", StringComparison.Ordinal)..],
        ];
    }

    /// <summary>What one request was answered: its status, its headers and its body with any trace id taken out.</summary>
    private sealed record Answer(string Path, int Expected, int Status, IHeaderDictionary Headers, string Body);

    /// <summary>
    /// The API on the shared seeded database with its origin set to <paramref name="origin"/> (left unset when null),
    /// in <paramref name="environment"/> (the test host's own default when null), under <see cref="Quick"/>,
    /// with a fault on every context it makes that the 503 cases arm.
    /// </summary>
    private sealed class CorsHost : IAsyncDisposable
    {
        private readonly WebApplicationFactory<Program> _factory = new();
        private readonly WebApplicationFactory<Program> _host;
        private readonly DatabaseFault _fault = new();

        public CorsHost(TestDatabase database, string? origin, string? environment = null)
        {
            var configured = _factory.WithWebHostBuilder(builder =>
            {
                if (origin is not null)
                {
                    builder.UseSetting(PageOriginCors.ConfigurationKey, origin);
                }
                if (environment is not null)
                {
                    builder.UseEnvironment(environment);
                }
            });
            _host = new DatabaseActivity().Host(configured, database, services =>
            {
                services.AddSingleton(Quick);
                services.ConfigureDbContext<SettlementDbContext>(options => options.AddInterceptors(_fault));
            });
        }

        /// <summary>Starts the host, as its first request would.</summary>
        public void Start() => _ = _host.Server;

        /// <summary>
        /// Every data answer from <paramref name="origin"/> (no <c>Origin</c> when null), in one order: each route's
        /// 200, the 404s, each route's 503, all from <paramref name="peer"/>; then each route's 429, from
        /// <paramref name="limitedPeer"/> once it has spent the limit.
        /// </summary>
        public async Task<IReadOnlyList<Answer>> AnswersAsync(
            Routes routes, string? origin, string peer, string limitedPeer, CancellationToken cancel)
        {
            var answers = new List<Answer>();
            foreach (var path in routes.All)
            {
                answers.Add(await SendAsync(path, origin, peer, 200, cancel));
            }
            foreach (var path in routes.Missing)
            {
                answers.Add(await SendAsync(path, origin, peer, 404, cancel));
            }

            _fault.Arm(WakeUpError.Create);
            try
            {
                foreach (var path in routes.All)
                {
                    answers.Add(await SendAsync(path, origin, peer, 503, cancel));
                }
            }
            finally
            {
                _fault.Disarm();
            }

            for (var i = 0; i < ClientAddressLimit.PermitLimit; i++)
            {
                var admitted = await SendAsync(routes.Customers, origin, limitedPeer, 200, cancel);
                Assert.Equal(200, admitted.Status);
            }
            foreach (var path in routes.All)
            {
                answers.Add(await SendAsync(path, origin, limitedPeer, 429, cancel));
            }
            return answers;
        }

        /// <summary>A GET of <paramref name="path"/> from <paramref name="peer"/>, carrying <paramref name="origin"/> when given.</summary>
        public async Task<Answer> SendAsync(string path, string? origin, string peer, int expected, CancellationToken cancel)
        {
            var query = path.IndexOf('?', StringComparison.Ordinal);
            var context = await _host.Server.SendAsync(request =>
            {
                request.Request.Method = HttpMethods.Get;
                request.Request.Path = query < 0 ? path : path[..query];
                request.Request.QueryString = query < 0 ? QueryString.Empty : new QueryString(path[query..]);
                request.Connection.RemoteIpAddress = IPAddress.Parse(peer);
                if (origin is not null)
                {
                    request.Request.Headers.Origin = origin;
                }
            }, cancel);
            var body = await new StreamReader(context.Response.Body).ReadToEndAsync(cancel);
            return new Answer(path, expected, context.Response.StatusCode, context.Response.Headers, WithoutTraceId(body));
        }

        public async ValueTask DisposeAsync()
        {
            await _host.DisposeAsync();
            await _factory.DisposeAsync();
        }

        /// <summary>A problem-details body with its <c>traceId</c> taken out, which differs on every request.</summary>
        private static string WithoutTraceId(string body)
        {
            if (body.Length == 0 || JsonNode.Parse(body) is not JsonObject json)
            {
                return body;
            }
            json.Remove("traceId");
            return json.ToJsonString();
        }
    }
}
