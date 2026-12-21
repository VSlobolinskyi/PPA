using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PpaSettlement.Api.Features.CustomerInvoices;
using PpaSettlement.Api.Features.Invoices;
using PpaSettlement.Api.Infrastructure.Pipeline;
using PpaSettlement.Core;
using PpaSettlement.Data.Commands;
using PpaSettlement.Data.Entities;
using PpaSettlement.IntegrationTests.Commands;
using PpaSettlement.IntegrationTests.Fixtures;
using PpaSettlement.Testing;

namespace PpaSettlement.IntegrationTests.Api;

/// <summary>
/// <c>GET /t/{key}/invoices/{id}</c> on a database where each tenant's November is settled and invoiced (SPEC.md
/// section 2, the public deployment and <c>Invoice</c>; rules I2, I3, I5, T1, T2): a draft's items, lines and tax lines
/// match its rows, its status follows its approval, an issued invoice shows its items, its issue date in JST and its
/// approval, a correction chain answers each invoice's status and links, another tenant's invoice is missing as an
/// unknown id is, the id is the route's only, and an id that is not a GUID is refused.
/// </summary>
[Trait("Kind", "integration")]
[Collection(SqlServerCollection.Name)]
public sealed class InvoicesRouteTests(SqlServerFixture sql, InvoicedMonths invoices) : IClassFixture<InvoicedMonths>
{
    /// <summary>The properties an invoice's answer has, in the order the API writes them.</summary>
    private static readonly string[] InvoiceProperties =
    [
        "id", "number", "status", "issueDate", "approval", "correctsInvoiceId", "correctedByInvoiceId",
        "billingMonth", "customerId", "settlementRunId", "createdAtUtc", "totalYen", "seller", "period", "buyer", "lines",
        "taxLines",
    ];

    private static readonly string[] LineProperties =
        ["siteCode", "kind", "description", "energyWh", "unitPriceYenPerKwh", "taxRatePercent", "amountYen"];

    private static readonly string[] TaxLineProperties = ["taxRatePercent", "taxableAmountYen", "taxYen"];

    /// <summary>
    /// Rule I2's draft half: tenant A's November, written, settled and invoiced through the commands, answers 200 as a
    /// draft with the seller's legal name and registration number, the billing month as a period, the buyer's name,
    /// and the lines, tax lines and total equal to the rows this test reads itself from the three invoice tables. None
    /// of the six items is empty. A draft has no issue date and no approval, and corrects and is corrected by none.
    /// </summary>
    [Fact]
    public async Task DraftInvoiceShowsItsItems()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var host = new SeededHost(invoices.Database.ConnectionString);
        using var client = host.CreateClient();
        var expected = await invoices.ReadAsync(invoices.A, invoices.NovemberA, cancel);
        Assert.Equal(6, expected.Lines.Count);

        using var response = await client.GetAsync($"/t/tenant-a/invoices/{invoices.NovemberA}", cancel);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using (var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel)))
        {
            Assert.Equal(InvoiceProperties, body.RootElement.EnumerateObject().Select(p => p.Name));
            Assert.Equal(["legalName", "registrationNumber"], body.RootElement.GetProperty("seller").EnumerateObject().Select(p => p.Name));
            Assert.Equal(["from", "to"], body.RootElement.GetProperty("period").EnumerateObject().Select(p => p.Name));
            Assert.Equal("2026-11-01", body.RootElement.GetProperty("period").GetProperty("from").GetString());
            Assert.Equal("2026-11-30", body.RootElement.GetProperty("period").GetProperty("to").GetString());
            Assert.Equal(["name"], body.RootElement.GetProperty("buyer").EnumerateObject().Select(p => p.Name));
            Assert.All(body.RootElement.GetProperty("lines").EnumerateArray(),
                line => Assert.Equal(LineProperties, line.EnumerateObject().Select(p => p.Name)));
            Assert.All(body.RootElement.GetProperty("taxLines").EnumerateArray(),
                line => Assert.Equal(TaxLineProperties, line.EnumerateObject().Select(p => p.Name)));
            Assert.Equal(["Ppa", "TopUp"], body.RootElement.GetProperty("lines").EnumerateArray()
                .Take(2).Select(l => l.GetProperty("kind").GetString()));
        }
        var answered = await response.Content.ReadFromJsonAsync<InvoiceItem>(cancel);
        Assert.NotNull(answered);

        Assert.Equal(
            (expected.Id, expected.Number, "2026-11", expected.SettlementRunId, expected.CreatedAtUtc, expected.TotalYen),
            (answered.Id, answered.Number, answered.BillingMonth, answered.SettlementRunId, answered.CreatedAtUtc, answered.TotalYen));
        Assert.Equal(InvoiceStatus.Draft, answered.Status);
        Assert.Null(answered.IssueDate);
        Assert.Null(answered.Approval);
        Assert.Null(answered.CorrectsInvoiceId);
        Assert.Null(answered.CorrectedByInvoiceId);
        Assert.Equal(new InvoiceSeller("Example Retail A (synthetic)", "T0000000000001"), answered.Seller);
        Assert.Equal(new InvoicePeriod(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30)), answered.Period);
        Assert.Equal(new InvoiceBuyer("Sample Buyer A (synthetic)"), answered.Buyer);
        Assert.Equal(expected.Lines, answered.Lines);
        Assert.Equal(expected.TaxLines, answered.TaxLines);
        Assert.Equal(answered.TaxLines.Sum(t => t.TaxableAmountYen + t.TaxYen), answered.TotalYen);

        // The six items, none empty: the seller's name and number, the period, what was supplied, each rate's total
        // and tax, the buyer's name.
        Assert.False(string.IsNullOrWhiteSpace(answered.Seller.LegalName));
        Assert.False(string.IsNullOrWhiteSpace(answered.Seller.RegistrationNumber));
        Assert.True(answered.Period.From < answered.Period.To);
        Assert.All(answered.Lines, l => Assert.False(string.IsNullOrWhiteSpace(l.Description)));
        Assert.NotEmpty(answered.TaxLines);
        Assert.All(answered.TaxLines, t => Assert.True(t.TaxableAmountYen > 0 && t.TaxYen > 0 && t.TaxRatePercent > 0));
        Assert.False(string.IsNullOrWhiteSpace(answered.Buyer.Name));
    }

    /// <summary>
    /// Rule T2: tenant B's invoice, which tenant B's route answers, is missing on tenant A's route, with the body an id
    /// no record has gets: every byte equal but the id and the trace id.
    /// </summary>
    [Fact]
    public async Task InvoiceOfAnotherTenantIsNotFound()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var host = new SeededHost(invoices.Database.ConnectionString);
        using var client = host.CreateClient();
        var invoiceB = invoices.NovemberB;
        using (var own = await client.GetAsync($"/t/tenant-b/invoices/{invoiceB}", cancel))
        {
            Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        }

        using var other = await client.GetAsync($"/t/tenant-a/invoices/{invoiceB}", cancel);
        var otherBody = await MissingRecordProblem.AssertAsync(other, $"No Invoice has the id {invoiceB}.", cancel);

        var unknownId = Guid.NewGuid();
        using var unknown = await client.GetAsync($"/t/tenant-a/invoices/{unknownId}", cancel);
        var unknownBody = await MissingRecordProblem.AssertAsync(unknown, $"No Invoice has the id {unknownId}.", cancel);
        Assert.Equal(
            MissingRecordProblem.Comparable(unknownBody, unknownId.ToString()),
            MissingRecordProblem.Comparable(otherBody, invoiceB.ToString()));
    }

    /// <summary>
    /// An id no invoice has answers 404 with the missing-record body, naming the id, on a tenant that has invoices: so
    /// the 404 comes from the id, not from an empty table.
    /// </summary>
    [Fact]
    public async Task UnknownInvoiceIsNotFound()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var host = new SeededHost(invoices.Database.ConnectionString);
        using var client = host.CreateClient();
        var id = Guid.NewGuid();

        using var response = await client.GetAsync($"/t/tenant-a/invoices/{id}", cancel);

        await MissingRecordProblem.AssertAsync(response, $"No Invoice has the id {id}.", cancel);
    }

    /// <summary>
    /// The id is the route's only: an <c>id</c> in the query string, and an <c>id</c> in a JSON body, each naming
    /// tenant A's invoice beside an id in the path no invoice has, answer the path id's 404, not the invoice. The body
    /// is never read at all: a GET for the invoice carrying a body that is not JSON, though it says it is, answers the
    /// invoice.
    /// </summary>
    [Fact]
    public async Task InvoiceIdIsReadFromTheRouteOnly()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var host = new SeededHost(invoices.Database.ConnectionString);
        using var client = host.CreateClient();
        var real = invoices.NovemberA;
        var unknownId = Guid.NewGuid();

        using (var query = await client.GetAsync($"/t/tenant-a/invoices/{unknownId}?id={real}", cancel))
        {
            await MissingRecordProblem.AssertAsync(query, $"No Invoice has the id {unknownId}.", cancel);
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, $"/t/tenant-a/invoices/{unknownId}")
        {
            Content = new StringContent($$"""{"id":"{{real}}"}""", Encoding.UTF8, "application/json"),
        };
        using (var body = await client.SendAsync(request, cancel))
        {
            await MissingRecordProblem.AssertAsync(body, $"No Invoice has the id {unknownId}.", cancel);
        }

        using var malformed = new HttpRequestMessage(HttpMethod.Get, $"/t/tenant-a/invoices/{real}")
        {
            Content = new StringContent("{not json", Encoding.UTF8, "application/json"),
        };
        using var ignored = await client.SendAsync(malformed, cancel);
        Assert.Equal(HttpStatusCode.OK, ignored.StatusCode);
        Assert.Equal(real, (await ignored.Content.ReadFromJsonAsync<InvoiceItem>(cancel))?.Id);
    }

    /// <summary>An id that is not a GUID fails to bind and answers the pipeline's 400, naming the id.</summary>
    [Fact]
    public async Task InvoiceRouteRefusesMalformedId()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var host = new SeededHost(sql.Seeded.ConnectionString);
        using var client = host.CreateClient();

        using var response = await client.GetAsync("/t/tenant-a/invoices/not-a-guid", cancel);

        await ValidationProblem.AssertAsync(response, "id", cancel);
    }

    /// <summary>
    /// Each invoice answers only its own lines and tax lines: tenant A's November draft and its September invoice,
    /// written directly with a line and a tax line of its own, each answer exactly the rows of their own invoice,
    /// though both are the same customer's and both rows' tables hold the other's.
    /// </summary>
    [Fact]
    public async Task InvoiceShowsOnlyItsOwnLines()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var host = new SeededHost(invoices.Database.ConnectionString);
        using var client = host.CreateClient();

        foreach (var id in new[] { invoices.NovemberA, invoices.SeptemberA })
        {
            var expected = await invoices.ReadAsync(invoices.A, id, cancel);
            Assert.NotEmpty(expected.Lines);

            var answered = await client.GetFromJsonAsync<InvoiceItem>($"/t/tenant-a/invoices/{id}", cancel);

            Assert.NotNull(answered);
            Assert.Equal(expected.Lines, answered.Lines);
            Assert.Equal(expected.TaxLines, answered.TaxLines);
        }
    }

    /// <summary>
    /// The status is derived from the invoice's approval: a draft answers <c>draft</c>, and once an <c>Approval</c>
    /// row for it is written the same route answers <c>issued</c>. The invoice is this test's own, an August draft
    /// written directly with a line, so the November draft the other tests read is never approved and no test depends
    /// on the order they run in.
    /// </summary>
    [Fact]
    public async Task InvoiceStatusFollowsItsApproval()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var host = new SeededHost(invoices.Database.ConnectionString);
        using var client = host.CreateClient();
        var august = await invoices.WriteInvoiceAsync(new DateOnly(2026, 8, 1), cancel);

        var draft = await client.GetFromJsonAsync<InvoiceItem>($"/t/tenant-a/invoices/{august}", cancel);
        Assert.NotNull(draft);
        Assert.Equal(InvoiceStatus.Draft, draft.Status);

        await invoices.ApproveAsync(august, new DateTime(2026, 12, 3, 0, 0, 0, DateTimeKind.Utc), cancel);

        var issued = await client.GetFromJsonAsync<InvoiceItem>($"/t/tenant-a/invoices/{august}", cancel);
        Assert.NotNull(issued);
        Assert.Equal(InvoiceStatus.Issued, issued.Status);
    }

    /// <summary>
    /// Rule I2: an issued invoice shows the six items. Tenant A's November on this test's own database, written,
    /// settled, invoiced and approved through the commands, answers 200 as <c>issued</c>, with its issue date, the
    /// approval as its row holds it, and none of the six items empty: the seller's name and registration number, the
    /// period, each line's description, each rate's taxable amount and tax, and the buyer's name.
    /// </summary>
    [Fact]
    public async Task IssuedInvoiceHasQualifiedItems()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.SeededAsync(sql, "inv_issued", cancel);
        var a = invoices.A;
        var (_, invoice) = await MonthOfReadings.DraftAsync(database, a, cancel);
        await using (var commands = new CommandHost(database))
        {
            var approved = await commands.SendAsync(new ApprovalCommand(a.Id, invoice, InvoicedMonths.Approver), cancel);
            Assert.True(approved.Succeeded, approved.ToString());
        }
        Approval row;
        await using (var read = database.NewContext(a.Id))
        {
            row = await read.Approvals.AsNoTracking().SingleAsync(x => x.InvoiceId == invoice, cancel);
        }
        await using var host = new SeededHost(database.ConnectionString);
        using var client = host.CreateClient();

        var answered = await client.GetFromJsonAsync<InvoiceItem>($"/t/tenant-a/invoices/{invoice}", cancel);

        Assert.NotNull(answered);
        Assert.Equal(InvoiceStatus.Issued, answered.Status);
        Assert.Equal(new InvoiceApproval(InvoicedMonths.Approver, row.ApprovedAtUtc), answered.Approval);
        Assert.Equal(DateOnly.FromDateTime(row.ApprovedAtUtc.AddHours(9)), answered.IssueDate);
        Assert.Null(answered.CorrectsInvoiceId);
        Assert.Null(answered.CorrectedByInvoiceId);

        Assert.False(string.IsNullOrWhiteSpace(answered.Seller.LegalName));
        Assert.False(string.IsNullOrWhiteSpace(answered.Seller.RegistrationNumber));
        Assert.Equal(new InvoicePeriod(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30)), answered.Period);
        Assert.Equal(6, answered.Lines.Count);
        Assert.All(answered.Lines, l => Assert.False(string.IsNullOrWhiteSpace(l.Description)));
        Assert.NotEmpty(answered.TaxLines);
        Assert.All(answered.TaxLines, t => Assert.True(t.TaxableAmountYen > 0 && t.TaxYen > 0 && t.TaxRatePercent > 0));
        Assert.False(string.IsNullOrWhiteSpace(answered.Buyer.Name));
    }

    /// <summary>
    /// The invoice names its customer: each tenant's November draft answers as its <c>customerId</c> the customer the
    /// class's setup invoiced, and that customer's invoices of the invoice's <c>billingMonth</c> list the invoice.
    /// </summary>
    [Fact]
    public async Task InvoiceNamesItsCustomer()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var host = new SeededHost(invoices.Database.ConnectionString);
        using var client = host.CreateClient();
        foreach (var (tenant, id) in new[] { (invoices.A, invoices.NovemberA), (invoices.B, invoices.NovemberB) })
        {
            var invoice = await client.GetFromJsonAsync<InvoiceItem>($"/t/{tenant.Key}/invoices/{id}", cancel);

            Assert.NotNull(invoice);
            Assert.Equal((tenant.Key, tenant.Customer), (tenant.Key, invoice.CustomerId));

            var listed = await client.GetFromJsonAsync<IReadOnlyList<CustomerInvoiceItem>>(
                $"/t/{tenant.Key}/customers/{invoice.CustomerId}/invoices?month={invoice.BillingMonth}", cancel);
            Assert.NotNull(listed);
            Assert.Contains(id, listed.Select(i => i.Id));
        }
    }

    /// <summary>
    /// Rule I3: "the issue date shown is the JST date of <c>ApprovedAtUtc</c>". An approval written as this test's
    /// own data at 2026-12-01T15:30:00Z, which is 2026-12-02T00:30 in JST, answers the issue date 2026-12-02, not the
    /// UTC date 2026-12-01, and the approval's instant as written, in UTC. The invoice is a May draft of its own.
    /// </summary>
    [Fact]
    public async Task IssueDateIsTheApprovalsJstDate()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var host = new SeededHost(invoices.Database.ConnectionString);
        using var client = host.CreateClient();
        var may = await invoices.WriteInvoiceAsync(new DateOnly(2026, 5, 1), cancel);
        var approvedAt = new DateTime(2026, 12, 1, 15, 30, 0, DateTimeKind.Utc);
        await invoices.ApproveAsync(may, approvedAt, cancel);

        using var response = await client.GetAsync($"/t/tenant-a/invoices/{may}", cancel);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using (var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel)))
        {
            Assert.Equal("2026-12-02", body.RootElement.GetProperty("issueDate").GetString());
            var approval = body.RootElement.GetProperty("approval");
            Assert.Equal(["approvedBy", "approvedAtUtc"], approval.EnumerateObject().Select(p => p.Name));
            Assert.Equal("2026-12-01T15:30:00Z", approval.GetProperty("approvedAtUtc").GetString());
        }
        var answered = await response.Content.ReadFromJsonAsync<InvoiceItem>(cancel);
        Assert.NotNull(answered);
        Assert.Equal(InvoiceStatus.Issued, answered.Status);
        Assert.Equal(new DateOnly(2026, 12, 2), answered.IssueDate);
        Assert.Equal(new InvoiceApproval(InvoicedMonths.Approver, approvedAt), answered.Approval);
        Assert.Equal(DateTimeKind.Utc, answered.Approval!.ApprovedAtUtc.Kind);
    }

    /// <summary>
    /// Section 2's <c>Invoice</c>: "superseded when another issued invoice corrects it". A June chain written as this
    /// test's own data: I1 issued, then I2, correcting I1, issued. I1 answers <c>superseded</c>, naming I2 as the
    /// invoice that corrects it; I2 answers <c>issued</c>, naming I1 as the invoice it corrects, and corrected by none.
    /// </summary>
    [Fact]
    public async Task SupersededInvoiceNamesItsCorrection()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var host = new SeededHost(invoices.Database.ConnectionString);
        using var client = host.CreateClient();
        var june = new DateOnly(2026, 6, 1);
        var first = await invoices.WriteInvoiceAsync(june, 1, null, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), cancel);
        await invoices.ApproveAsync(first, new DateTime(2026, 12, 1, 1, 0, 0, DateTimeKind.Utc), cancel);
        var second = await invoices.WriteInvoiceAsync(june, 2, first, new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc), cancel);
        await invoices.ApproveAsync(second, new DateTime(2026, 12, 2, 1, 0, 0, DateTimeKind.Utc), cancel);

        var one = await client.GetFromJsonAsync<InvoiceItem>($"/t/tenant-a/invoices/{first}", cancel);
        var two = await client.GetFromJsonAsync<InvoiceItem>($"/t/tenant-a/invoices/{second}", cancel);

        Assert.NotNull(one);
        Assert.NotNull(two);
        Assert.Equal(InvoiceStatus.Superseded, one.Status);
        Assert.Null(one.CorrectsInvoiceId);
        Assert.Equal(second, one.CorrectedByInvoiceId);
        Assert.Equal(InvoiceStatus.Issued, two.Status);
        Assert.Equal(first, two.CorrectsInvoiceId);
        Assert.Null(two.CorrectedByInvoiceId);
        Assert.Equal(new DateOnly(2026, 12, 1), one.IssueDate);
        Assert.Equal(new DateOnly(2026, 12, 2), two.IssueDate);
    }

    /// <summary>
    /// A correction still a draft supersedes nothing: section 2 counts only "another issued invoice". A July chain
    /// written as this test's own data: I1 issued, and I2, correcting I1, a draft. I1 answers <c>issued</c>, corrected
    /// by none; I2 answers <c>draft</c>, naming I1 as the invoice it corrects, with no issue date and no approval.
    /// </summary>
    [Fact]
    public async Task DraftCorrectionLeavesTheCurrentIssued()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var host = new SeededHost(invoices.Database.ConnectionString);
        using var client = host.CreateClient();
        var july = new DateOnly(2026, 7, 1);
        var first = await invoices.WriteInvoiceAsync(july, 1, null, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), cancel);
        await invoices.ApproveAsync(first, new DateTime(2026, 12, 1, 1, 0, 0, DateTimeKind.Utc), cancel);
        var second = await invoices.WriteInvoiceAsync(july, 2, first, new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc), cancel);

        var one = await client.GetFromJsonAsync<InvoiceItem>($"/t/tenant-a/invoices/{first}", cancel);
        var two = await client.GetFromJsonAsync<InvoiceItem>($"/t/tenant-a/invoices/{second}", cancel);

        Assert.NotNull(one);
        Assert.NotNull(two);
        Assert.Equal(InvoiceStatus.Issued, one.Status);
        Assert.Null(one.CorrectedByInvoiceId);
        Assert.Equal(InvoiceStatus.Draft, two.Status);
        Assert.Equal(first, two.CorrectsInvoiceId);
        Assert.Null(two.CorrectedByInvoiceId);
        Assert.Null(two.IssueDate);
        Assert.Null(two.Approval);
    }
}

/// <summary>The pipeline's 400 body, as the API answers input that fails to bind or to validate.</summary>
internal static class ValidationProblem
{
    /// <summary>
    /// Checks that <paramref name="response"/> is the pipeline's 400: the status, the problem content type, RFC 9110's
    /// 400 type, a trace id, and an error under <paramref name="field"/>, matched without regard to case.
    /// </summary>
    public static async Task AssertAsync(HttpResponseMessage response, string field, CancellationToken cancel)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel));
        Assert.Equal(400, body.RootElement.GetProperty("status").GetInt32());
        Assert.Equal(ProblemResponses.BadRequestType, body.RootElement.GetProperty("type").GetString());
        Assert.Contains(body.RootElement.GetProperty("errors").EnumerateObject(),
            e => string.Equals(e.Name, field, StringComparison.OrdinalIgnoreCase));
        Assert.False(string.IsNullOrEmpty(body.RootElement.GetProperty("traceId").GetString()));
    }
}

/// <summary>
/// A seeded database of its own where each tenant's November is written through the reading command, settled through
/// the settlement command and invoiced through the invoicing command, once per test class that reads the invoice
/// routes: tenant A on section 9.1's values, tenant B on section 9.2's. Tenant A's customer also has a September
/// invoice written directly, with a line and a tax line of its own, so an answer that mixed two invoices' rows, or two
/// months', is wrong. Dropped after the class's last test.
/// </summary>
public sealed class InvoicedMonths(SqlServerFixture sql) : IAsyncLifetime
{
    /// <summary>The database. Its connection string holds the password: never print it.</summary>
    public TestDatabase Database { get; private set; } = null!;

    public Seeded.TenantIds A { get; } = Seeded.Tenant("tenant-a");

    public Seeded.TenantIds B { get; } = Seeded.Tenant("tenant-b");

    /// <summary>Tenant A's November run, which its November draft prices.</summary>
    public Guid NovemberRunA { get; private set; }

    /// <summary>Tenant A's November draft, made by the invoicing command.</summary>
    public Guid NovemberA { get; private set; }

    /// <summary>Tenant B's November draft, made by the invoicing command.</summary>
    public Guid NovemberB { get; private set; }

    /// <summary>Tenant A's September invoice, written directly.</summary>
    public Guid SeptemberA { get; private set; }

    public async ValueTask InitializeAsync()
    {
        var cancel = TestContext.Current.CancellationToken;
        Database = await TestDatabase.SeededAsync(sql, "invoice_routes", cancel);
        try
        {
            await using var host = new CommandHost(Database);
            var drafts = new Dictionary<string, (Guid Run, Guid Invoice)>(StringComparer.Ordinal);
            foreach (var (tenant, plantWh, siteWh) in new[] { (A, 1_000L, new long[] { 400, 700, 200 }), (B, 1_001L, [600, 250, 400]) })
            {
                var sites = await MonthOfReadings.SitesAsync(Database, tenant.Id, cancel);
                await MonthOfReadings.WriteMonthAsync(host, tenant, sites, plantWh, siteWh, cancel);
                var run = await host.SendAsync(new SettlementCommand(tenant.Id, tenant.Customer, MonthOfReadings.November.FirstDay), cancel);
                Assert.True(run.Succeeded, run.ToString());
                var invoice = await host.SendAsync(new InvoicingCommand(tenant.Id, run.Value), cancel);
                Assert.True(invoice.Succeeded, invoice.ToString());
                drafts[tenant.Key] = (run.Value, invoice.Value);
            }
            (NovemberRunA, NovemberA) = drafts[A.Key];
            NovemberB = drafts[B.Key].Invoice;
            SeptemberA = await WriteInvoiceAsync(new DateOnly(2026, 9, 1), cancel);
        }
        catch
        {
            await Database.DisposeAsync();
            Database = null!;
            throw;
        }
    }

    /// <summary>The approver's name the tests give, synthetic.</summary>
    public const string Approver = "Approver A (synthetic)";

    /// <summary>
    /// A draft of tenant A's customer for <paramref name="month"/>, written directly as test data: the month's first
    /// invoice, made 2026-12-01T00:00Z, correcting none.
    /// </summary>
    public Task<Guid> WriteInvoiceAsync(DateOnly month, CancellationToken cancel) =>
        WriteInvoiceAsync(month, 1, null, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), cancel);

    /// <summary>
    /// A draft of tenant A's customer for <paramref name="month"/>, written directly as test data: the invoice, one PPA
    /// line of site S01 and its tax line at 10%, its number naming the month and ending in <paramref name="n"/>, made
    /// at <paramref name="createdAtUtc"/> and correcting <paramref name="correctsInvoiceId"/>, if any, as a link of a
    /// correction chain the invoicing command would write. It names tenant A's November run as the run it prices,
    /// since a run of its own month would need that month's readings: the routes never compare an invoice's month with
    /// its run's.
    /// </summary>
    public async Task<Guid> WriteInvoiceAsync(
        DateOnly month, int n, Guid? correctsInvoiceId, DateTime createdAtUtc, CancellationToken cancel)
    {
        var sites = await MonthOfReadings.SitesAsync(Database, A.Id, cancel);
        var label = month.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        var invoice = new Invoice
        {
            Id = Guid.NewGuid(),
            TenantId = A.Id,
            CustomerId = A.Customer,
            SettlementRunId = NovemberRunA,
            BillingMonth = month,
            Number = string.Create(
                CultureInfo.InvariantCulture, $"tenant-a-{month.ToString("yyyyMM", CultureInfo.InvariantCulture)}-C01-{n}"),
            CorrectsInvoiceId = correctsInvoiceId,
            CreatedAtUtc = createdAtUtc,
            TotalYen = 1_100m,
        };
        await using var write = Database.NewContext(A.Id);
        write.Invoices.Add(invoice);
        write.InvoiceLines.Add(new InvoiceLine
        {
            Id = Guid.NewGuid(),
            TenantId = A.Id,
            InvoiceId = invoice.Id,
            SiteId = sites["S01"],
            Kind = LineKind.Ppa,
            Description = $"Electricity, PPA share, site S01, {label}",
            EnergyWh = 59_783,
            UnitPriceYenPerKwh = 18.40m,
            TaxRatePercent = 10,
            AmountYen = 1_000m,
        });
        write.InvoiceTaxLines.Add(new InvoiceTaxLine
        {
            Id = Guid.NewGuid(),
            TenantId = A.Id,
            InvoiceId = invoice.Id,
            TaxRatePercent = 10,
            TaxableAmountYen = 1_000m,
            TaxYen = 100m,
        });
        await write.SaveChangesAsync(cancel);
        return invoice.Id;
    }

    /// <summary>
    /// Issues tenant A's invoice <paramref name="invoice"/> by an <c>Approval</c> written directly as test data, by
    /// <see cref="Approver"/> at <paramref name="approvedAtUtc"/>, as the approval command would write it.
    /// </summary>
    public async Task ApproveAsync(Guid invoice, DateTime approvedAtUtc, CancellationToken cancel)
    {
        await using var write = Database.NewContext(A.Id);
        write.Approvals.Add(new Approval
        {
            Id = Guid.NewGuid(),
            TenantId = A.Id,
            InvoiceId = invoice,
            ApprovedBy = Approver,
            ApprovedAtUtc = approvedAtUtc,
        });
        await write.SaveChangesAsync(cancel);
    }

    /// <summary>
    /// An invoice as its rows hold it, read by the test itself from the three invoice tables and the sites: the row,
    /// its lines ordered by site code ordinally and then kind, and its tax lines by rate.
    /// </summary>
    public async Task<InvoiceRows> ReadAsync(Seeded.TenantIds tenant, Guid invoiceId, CancellationToken cancel)
    {
        await using var read = Database.NewContext(tenant.Id);
        var row = await read.Invoices.SingleAsync(i => i.Id == invoiceId, cancel);
        var codes = await read.Sites.ToDictionaryAsync(s => s.Id, s => s.Code, cancel);
        var lines = (await read.InvoiceLines.Where(l => l.InvoiceId == invoiceId).ToListAsync(cancel))
            .OrderBy(l => codes[l.SiteId], StringComparer.Ordinal)
            .ThenBy(l => l.Kind)
            .Select(l => new InvoiceLineItem(
                codes[l.SiteId], l.Kind.ToString(), l.Description, l.EnergyWh, l.UnitPriceYenPerKwh, l.TaxRatePercent, l.AmountYen))
            .ToList();
        var taxLines = (await read.InvoiceTaxLines.Where(t => t.InvoiceId == invoiceId).ToListAsync(cancel))
            .OrderBy(t => t.TaxRatePercent)
            .Select(t => new InvoiceTaxLineItem(t.TaxRatePercent, t.TaxableAmountYen, t.TaxYen))
            .ToList();
        return new InvoiceRows(row.Id, row.Number, row.SettlementRunId, row.CreatedAtUtc, row.TotalYen, lines, taxLines);
    }

    // No database to drop when the setup failed: SeededAsync drops its own on a failed seed, and InitializeAsync drops
    // it and clears the property on a failed setup.
    public ValueTask DisposeAsync() => Database is { } database ? database.DisposeAsync() : default;
}

/// <summary>An invoice's row, lines and tax lines as a test reads them from the tables, in the routes' order.</summary>
public sealed record InvoiceRows(
    Guid Id,
    string Number,
    Guid SettlementRunId,
    DateTime CreatedAtUtc,
    decimal TotalYen,
    IReadOnlyList<InvoiceLineItem> Lines,
    IReadOnlyList<InvoiceTaxLineItem> TaxLines);
