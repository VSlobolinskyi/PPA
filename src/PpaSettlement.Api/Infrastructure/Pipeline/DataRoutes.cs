using FastEndpoints;
using PpaSettlement.Api.Infrastructure.Tenancy;

namespace PpaSettlement.Api.Infrastructure.Pipeline;

/// <summary>
/// The data routes, <c>/t/{key}/...</c>: the one group every route that reads the database joins, and the one place
/// the per-address limit (rule R5) and the page's CORS policy (rule R6, <see cref="PageOriginCors"/>) are applied to
/// them. Each route names its path below the prefix and calls <c>Group&lt;DataRoutes&gt;()</c>; a route outside the
/// group, <c>/health</c> and <c>/robots.txt</c> among them, is neither limited nor counted, and allows no origin. The
/// limit and the policy are bound to the endpoints themselves, not to a path prefix, so a path's casing, a trailing
/// slash or an encoded segment reaches the same endpoint, limit and policy, and a path under <c>/t/{key}/</c> that no
/// data route matches is not one.
/// </summary>
public sealed class DataRoutes : Group
{
    /// <summary>The group's prefix: <see cref="RouteTenancy.Prefix"/>, then the parameter the tenant is resolved from.</summary>
    public const string Prefix = RouteTenancy.Prefix + "/{" + RouteTenancy.KeyParameter + "}";

    public DataRoutes() =>
        Configure(Prefix, endpoint => endpoint.Options(route => route
            .RequireRateLimiting(ClientAddressLimit.PolicyName)
            .RequireCors(PageOriginCors.PolicyName)));
}
