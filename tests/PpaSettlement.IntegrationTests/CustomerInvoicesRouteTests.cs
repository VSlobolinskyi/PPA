using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using PpaSettlement.Api.CustomerInvoices;
using PpaSettlement.Api.Invoices;
using PpaSettlement.Testing;

namespace PpaSettlement.IntegrationTests;

/// <summary>
/// <c>GET /t/{key}/customers/{id}/invoices?month=yyyy-MM</c> on a database where each tenant's November is settled and
/// invoiced, and tenant A's customer has a September invoice too (SPEC.md section 2, the public deployment; rules H2,
/// T1, T2): the month's invoices match their rows, a month with none lists none, another tenant's customer is missing
/// as an unknown id is, the id is the route's only, and the month is the query string's only and must be a month.
/// </summary>
[Trait("Kind", "integration")]
[Collection(SqlServerCollection.Name)]
public sealed class CustomerInvoicesRouteTests(InvoicedMonths invoices) : IClassFixture<InvoicedMonths>
{
    /// <summary>The properties a listed invoice has, in the order the API writes them.</summary>
    private static readonly string[] ItemProperties =
        ["id", "number", "status", "settlementRunId", "createdAtUtc", "totalYen"];

    /// <summary>
    /// Tenant A's November, written, settled and invoiced through the commands, lists one invoice for
    /// <c>?month=2026-11</c>: the draft, its fields equal to its row, though the customer has a September invoice too.
    /// </summary>
    [Fact]
    public async Task CustomerInvoicesListTheMonthsDraft()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var host = new SeededHost(invoices.Database.ConnectionString);
        using var client = host.CreateClient();
        var row = await invoices.ReadAsync(invoices.A, invoices.NovemberA, cancel);

        using var response = await client.GetAsync($"/t/tenant-a/customers/{invoices.A.Customer}/invoices?month=2026-11", cancel);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using (var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel)))
        {
            Assert.All(body.RootElement.EnumerateArray(),
                item => Assert.Equal(ItemProperties, item.EnumerateObject().Select(p => p.Name)));
        }
        var answered = await response.Content.ReadFromJsonAsync<List<CustomerInvoiceItem>>(cancel);
        Assert.NotNull(answered);
        var item = Assert.Single(answered);
        Assert.Equal(
            new CustomerInvoiceItem(row.Id, row.Number, InvoiceStatus.Draft, row.SettlementRunId, row.CreatedAtUtc, row.TotalYen),
            item);
    }

    /// <summary>
    /// Rule T2: tenant B's customer, whose invoices tenant B's route lists, is missing on tenant A's route, with the
    /// body an id no customer has gets: every byte equal but the id and the trace id.
    /// </summary>
    [Fact]
    public async Task InvoicesOfAnotherTenantsCustomerAreNotFound()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var host = new SeededHost(invoices.Database.ConnectionString);
        using var client = host.CreateClient();
        var customerB = invoices.B.Customer;
        using (var own = await client.GetAsync($"/t/tenant-b/customers/{customerB}/invoices?month=2026-11", cancel))
        {
            Assert.Equal(HttpStatusCode.OK, own.StatusCode);
            var listed = await own.Content.ReadFromJsonAsync<List<CustomerInvoiceItem>>(cancel);
            Assert.Equal(invoices.NovemberB, Assert.Single(listed!).Id);
        }

        using var other = await client.GetAsync($"/t/tenant-a/customers/{customerB}/invoices?month=2026-11", cancel);
        var otherBody = await MissingRecordProblem.AssertAsync(other, $"No Customer has the id {customerB}.", cancel);

        var unknownId = Guid.NewGuid();
        using var unknown = await client.GetAsync($"/t/tenant-a/customers/{unknownId}/invoices?month=2026-11", cancel);
        var unknownBody = await MissingRecordProblem.AssertAsync(unknown, $"No Customer has the id {unknownId}.", cancel);
        Assert.Equal(
            MissingRecordProblem.Comparable(unknownBody, unknownId.ToString()),
            MissingRecordProblem.Comparable(otherBody, customerB.ToString()));
    }

    /// <summary>
    /// An id no customer has answers 404 with the missing-record body naming <c>Customer</c>, not an empty list: the
    /// list is a customer's, and there is no such customer.
    /// </summary>
    [Fact]
    public async Task InvoicesOfAnUnknownCustomerAreNotFound()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var host = new SeededHost(invoices.Database.ConnectionString);
        using var client = host.CreateClient();
        var id = Guid.NewGuid();

        using var response = await client.GetAsync($"/t/tenant-a/customers/{id}/invoices?month=2026-11", cancel);

        await MissingRecordProblem.AssertAsync(response, $"No Customer has the id {id}.", cancel);
    }

    /// <summary>A month in which the customer has no invoice answers 200 with an empty list: the customer exists.</summary>
    [Fact]
    public async Task MonthWithNoInvoiceListsNone()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var host = new SeededHost(invoices.Database.ConnectionString);
        using var client = host.CreateClient();

        using var response = await client.GetAsync($"/t/tenant-a/customers/{invoices.A.Customer}/invoices?month=2026-10", cancel);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("[]", await response.Content.ReadAsStringAsync(cancel));
    }

    /// <summary>
    /// The month is required and must be a month written <c>yyyy-MM</c>: none, a month that does not exist, a date and
    /// a month's name each answer the pipeline's 400, naming <c>month</c>.
    /// </summary>
    [Fact]
    public async Task CustomerInvoicesRefuseAMalformedMonth()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var host = new SeededHost(invoices.Database.ConnectionString);
        using var client = host.CreateClient();
        var path = $"/t/tenant-a/customers/{invoices.A.Customer}/invoices";

        foreach (var query in new[] { "", "?month=2026-13", "?month=2026-11-01", "?month=November" })
        {
            using var response = await client.GetAsync(path + query, cancel);
            await ValidationProblem.AssertAsync(response, "month", cancel);
        }
    }

    /// <summary>
    /// Each field from its one source. The customer's id is the route's: an <c>id</c> in the query string naming tenant
    /// A's customer, beside an id in the path no customer has, answers the path id's 404. The month is the query
    /// string's: a JSON body naming November, with no <c>month</c> in the query string, is not read, and the route
    /// answers the missing month's 400, not November's draft.
    /// </summary>
    [Fact]
    public async Task CustomerInvoicesReadEachFieldFromItsSource()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var host = new SeededHost(invoices.Database.ConnectionString);
        using var client = host.CreateClient();
        var unknownId = Guid.NewGuid();

        using (var query = await client.GetAsync(
            $"/t/tenant-a/customers/{unknownId}/invoices?month=2026-11&id={invoices.A.Customer}", cancel))
        {
            await MissingRecordProblem.AssertAsync(query, $"No Customer has the id {unknownId}.", cancel);
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, $"/t/tenant-a/customers/{invoices.A.Customer}/invoices")
        {
            Content = new StringContent("""{"month":"2026-11"}""", Encoding.UTF8, "application/json"),
        };
        using var body = await client.SendAsync(request, cancel);
        await ValidationProblem.AssertAsync(body, "month", cancel);
    }
}
