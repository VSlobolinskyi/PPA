using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using PpaSettlement.Api.Infrastructure.Pipeline;
using PpaSettlement.Api.Infrastructure.Tenancy;

namespace PpaSettlement.Tests.Api;

/// <summary>
/// Rule R5 against rule T1's routes, on the host alone: the per-address limit is bound to the data routes' group, while
/// a route is a tenant's by its pattern, so the two are checked against each other here.
/// </summary>
[Trait("Kind", "unit")]
public sealed class TenantRouteLimitTests
{
    /// <summary>The four data routes, as their patterns read.</summary>
    private static readonly string[] DataRoutes =
    [
        "t/{key}/customers",
        "t/{key}/customers/{id}/invoices",
        "t/{key}/invoices/{id}",
        "t/{key}/runs/{id}",
    ];

    /// <summary>
    /// Every route the host maps whose pattern starts <c>/t/{key}/</c>, the four data routes among them, carries the
    /// per-address limit's policy, and no other route carries it: a tenant route mapped outside the data routes'
    /// group, which would read the database unlimited, fails here, naming it.
    /// </summary>
    [Fact]
    public async Task EveryTenantRouteIsLimited()
    {
        await using var host = new ApiHost();
        var routes = host.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().ToList();

        var tenantRoutes = routes.Where(RouteTenancy.IsTenantRoute).Select(Pattern).ToList();
        Assert.All(DataRoutes, route => Assert.Contains(route, tenantRoutes));

        var wrong = routes
            .Where(route => RouteTenancy.IsTenantRoute(route) != IsLimited(route))
            .Select(route => RouteTenancy.IsTenantRoute(route)
                ? $"/{Pattern(route)}: a tenant route without the policy \"{ClientAddressLimit.PolicyName}\""
                : $"/{Pattern(route)}: the policy \"{ClientAddressLimit.PolicyName}\" on a route that is not a tenant's")
            .ToList();
        Assert.True(wrong.Count == 0,
            "Routes whose limit does not match their tenancy (rule R5):" + Environment.NewLine + string.Join(Environment.NewLine, wrong));
    }

    private static string Pattern(RouteEndpoint route) => route.RoutePattern.RawText?.TrimStart('/') ?? "";

    /// <summary>
    /// Whether the rate limiter applies the policy to the route: as the middleware reads the metadata, the last
    /// <see cref="EnableRateLimitingAttribute"/> names it and no <see cref="DisableRateLimitingAttribute"/> is present.
    /// </summary>
    private static bool IsLimited(RouteEndpoint route) =>
        route.Metadata.GetMetadata<DisableRateLimitingAttribute>() is null
        && route.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName == ClientAddressLimit.PolicyName;
}
