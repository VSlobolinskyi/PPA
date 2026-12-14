using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace PpaSettlement.IntegrationTests;

[Trait("Kind", "integration")]
[Collection(SqlServerCollection.Name)]
public sealed class PublicRoutesTests(SqlServerFixture sql)
{
    /// <summary>The methods a public route may accept: reads only.</summary>
    private static readonly string[] ReadMethods = ["GET", "HEAD"];

    private static readonly string[] WriteMethods = ["POST", "PUT", "PATCH", "DELETE"];

    /// <summary>The value a route parameter gets when the test calls the route.</summary>
    private static readonly Guid SampleId = new("5f0c2a9e-7b14-4d3a-8e61-2c9b4d7a1f30");

    /// <summary>
    /// Rule R1: no HTTP route writes. Every route the host maps, read from its endpoint data source, accepts only GET
    /// or HEAD; each answers POST, PUT, PATCH and DELETE with 404 or 405; and no table's rows change on the container
    /// database the host is connected to.
    /// </summary>
    [Fact]
    public async Task PublicRoutesAreReadOnly()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.MigratedAsync(sql, "routes", cancel);
        await using var factory = new WebApplicationFactory<Program>();
        await using var host = factory.WithWebHostBuilder(builder =>
            builder.UseSetting($"ConnectionStrings:{Program.ConnectionStringName}", database.ConnectionString));
        using var client = host.CreateClient();

        var routes = host.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().ToList();
        Assert.NotEmpty(routes);

        var wrong = new List<string>();
        foreach (var route in routes)
        {
            var methods = route.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? [];
            if (methods.Count == 0)
            {
                wrong.Add($"any method {Display(route)}: the route accepts every method");
            }
            wrong.AddRange(methods
                .Where(m => !ReadMethods.Contains(m, StringComparer.OrdinalIgnoreCase))
                .Select(m => $"{m} {Display(route)}"));
        }

        var before = await TableStatesAsync(database, cancel);
        foreach (var route in routes)
        {
            var path = SamplePath(route.RoutePattern);
            // The reads run inside the comparison too: a GET that writes breaks R1 as surely as a POST. Any status.
            foreach (var method in ReadMethods)
            {
                using var read = new HttpRequestMessage(new HttpMethod(method), path);
                using var answered = await client.SendAsync(read, cancel);
            }
            foreach (var method in WriteMethods)
            {
                using var request = new HttpRequestMessage(new HttpMethod(method), path)
                {
                    Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json"),
                };
                using var response = await client.SendAsync(request, cancel);
                if (response.StatusCode is not (HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed))
                {
                    wrong.Add($"{method} {path} answered {(int)response.StatusCode}, not 404 or 405");
                }
            }
        }
        var after = await TableStatesAsync(database, cancel);

        wrong.AddRange(before.Keys.Where(t => before[t] != after[t]).Select(t => $"table {t} changed: {before[t]} -> {after[t]}"));
        Assert.True(wrong.Count == 0,
            "Public routes must only read (rule R1); these do not:" + Environment.NewLine + string.Join(Environment.NewLine, wrong));
    }

    private static string Display(RouteEndpoint route) => "/" + route.RoutePattern.RawText?.TrimStart('/');

    /// <summary>The route's path with each parameter given a sample value: the id for a Guid, a word otherwise.</summary>
    private static string SamplePath(RoutePattern pattern)
    {
        var segments = pattern.PathSegments.Select(segment => string.Concat(segment.Parts.Select(part => part switch
        {
            RoutePatternLiteralPart literal => literal.Content,
            RoutePatternSeparatorPart separator => separator.Content,
            RoutePatternParameterPart parameter => parameter.Name.EndsWith("id", StringComparison.OrdinalIgnoreCase)
                ? SampleId.ToString()
                : "sample",
            _ => "",
        })));
        return "/" + string.Join('/', segments);
    }

    /// <summary>Each table's row count and checksum of its rows.</summary>
    private static async Task<Dictionary<string, string>> TableStatesAsync(TestDatabase database, CancellationToken cancel)
    {
        await using var context = database.NewContext();
        var connection = context.Database.GetDbConnection();
        await connection.OpenAsync(cancel);
        var states = new Dictionary<string, string>(StringComparer.Ordinal);
        var defaultSchema = context.Model.GetDefaultSchema() ?? "dbo";
        var tables = context.Model.GetEntityTypes()
            .Where(e => e.GetTableName() is not null)
            .Select(e => (Schema: e.GetSchema() ?? defaultSchema, Name: e.GetTableName()!))
            .Distinct();
        foreach (var (schema, name) in tables)
        {
            var table = $"{Bracket(schema)}.{Bracket(name)}";
            await using var command = connection.CreateCommand();
            // The names come from the model, not from input, bracketed as QUOTENAME would.
            command.CommandText = $"SELECT COUNT_BIG(*), CHECKSUM_AGG(BINARY_CHECKSUM(*)) FROM {table}";
            await using var reader = await command.ExecuteReaderAsync(cancel);
            await reader.ReadAsync(cancel);
            var checksum = reader.IsDBNull(1) ? "none" : reader.GetInt32(1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            states[table] = $"{reader.GetInt64(0)} rows, checksum {checksum}";
        }
        return states;
    }

    private static string Bracket(string name) => "[" + name.Replace("]", "]]") + "]";
}
