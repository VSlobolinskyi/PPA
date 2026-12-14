using Finbuckle.MultiTenant.Abstractions;
using Finbuckle.MultiTenant.Extensions;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.EntityFrameworkCore;
using PpaSettlement.Api.Pipeline;
using PpaSettlement.Data;

namespace PpaSettlement.Api.Tenancy;

/// <summary>
/// The tenant a request names in its route (rule T1). A tenant route is one whose pattern starts <c>/t/{key}/</c>;
/// for it, Finbuckle.MultiTenant's resolver reads <c>{key}</c> from the matched route, <see cref="TenantStore"/>
/// finds the <c>Tenant</c> row with exactly that key, and <see cref="TenantScopeMiddleware"/> scopes the request's
/// database context to it, or answers 404 when no tenant has the key. Every other route is left alone.
/// </summary>
public static class RouteTenancy
{
    /// <summary>The first segment of every tenant route, <c>/t/{key}/...</c>.</summary>
    public const string Prefix = "t";

    /// <summary>The route parameter that names the tenant, the second segment of a tenant route.</summary>
    public const string KeyParameter = "key";

    /// <summary>The services: the strategy reading the route's key, and the store, scoped to share the request's context.</summary>
    public static IServiceCollection AddRouteTenancy(this IServiceCollection services)
    {
        services.AddMultiTenant<RouteTenant>()
            .WithDelegateStrategy<HttpContext, RouteTenant>(httpContext =>
                Task.FromResult(httpContext.GetRouteValue(KeyParameter) as string))
            .WithStore<TenantStore>(ServiceLifetime.Scoped);
        return services;
    }

    /// <summary>The middleware, after routing has matched an endpoint and set its route values.</summary>
    public static IApplicationBuilder UseRouteTenancy(this IApplicationBuilder app) =>
        app.UseMiddleware<TenantScopeMiddleware>();

    /// <summary>
    /// Whether the endpoint is a tenant route: its pattern's first segment is the literal <c>t</c> and its second the
    /// parameter <c>{key}</c>, each alone in its segment. The one decision both for resolving a tenant and for
    /// requiring one; a <c>{key}</c> anywhere else is an ordinary parameter.
    /// </summary>
    public static bool IsTenantRoute(Endpoint? endpoint) =>
        endpoint is RouteEndpoint { RoutePattern.PathSegments: [var first, var second, ..] }
        && first.Parts is [RoutePatternLiteralPart { Content: Prefix }]
        && second.Parts is [RoutePatternParameterPart { Name: KeyParameter }];
}

/// <summary>A tenant as Finbuckle.MultiTenant holds it: its id as text, its key as the identifier, and its id.</summary>
public sealed record RouteTenant : ITenantInfo
{
    public RouteTenant(Guid tenantId, string key)
    {
        TenantId = tenantId;
        Id = tenantId.ToString();
        Identifier = key;
    }

    /// <summary>The <c>Tenant</c> row's id, which <see cref="SettlementDbContext.CurrentTenantId"/> takes.</summary>
    public Guid TenantId { get; }

    public string Id { get; }

    public string Identifier { get; }
}

/// <summary>
/// The tenants, read from the <c>Tenant</c> rows through the request's own <see cref="SettlementDbContext"/>
/// (<c>Tenant</c> has no tenant filter). A key matches only exactly: the column's collation ignores case and trailing
/// spaces, so the row it finds is checked ordinally too. Read-only: the seed job is the tenants' one writer (rule
/// R2), so every write is refused.
/// </summary>
public sealed class TenantStore(SettlementDbContext context) : IMultiTenantStore<RouteTenant>
{
    public async Task<RouteTenant?> GetByIdentifierAsync(string identifier)
    {
        var found = await context.Tenants.AsNoTracking()
            .Where(t => t.Key == identifier)
            .Select(t => new RouteTenant(t.Id, t.Key))
            .ToListAsync();
        return found.SingleOrDefault(t => string.Equals(t.Identifier, identifier, StringComparison.Ordinal));
    }

    public async Task<RouteTenant?> GetAsync(string id) =>
        Guid.TryParse(id, out var tenantId)
            ? await context.Tenants.AsNoTracking()
                .Where(t => t.Id == tenantId)
                .Select(t => new RouteTenant(t.Id, t.Key))
                .SingleOrDefaultAsync()
            : null;

    public async Task<IEnumerable<RouteTenant>> GetAllAsync() =>
        await context.Tenants.AsNoTracking().OrderBy(t => t.Key).Select(t => new RouteTenant(t.Id, t.Key)).ToListAsync();

    public async Task<IEnumerable<RouteTenant>> GetAllAsync(int take, int skip) =>
        await context.Tenants.AsNoTracking().OrderBy(t => t.Key).Skip(skip).Take(take)
            .Select(t => new RouteTenant(t.Id, t.Key)).ToListAsync();

    public Task<bool> AddAsync(RouteTenant tenantInfo) => Task.FromResult(false);

    public Task<bool> UpdateAsync(RouteTenant tenantInfo) => Task.FromResult(false);

    public Task<bool> RemoveAsync(string identifier) => Task.FromResult(false);
}

/// <summary>
/// For a tenant route (<see cref="RouteTenancy.IsTenantRoute"/>): resolves the tenant through Finbuckle.MultiTenant's
/// resolver; when no tenant has the key, throws <see cref="NotFoundException"/>, answered as the pipeline's one 404
/// for a missing record; otherwise makes it the request's tenant and sets
/// <see cref="SettlementDbContext.CurrentTenantId"/> on the same scoped context the handler gets. Any other route
/// passes untouched, resolving no tenant and no context.
/// </summary>
public sealed class TenantScopeMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext httpContext)
    {
        if (!RouteTenancy.IsTenantRoute(httpContext.GetEndpoint()))
        {
            await next(httpContext);
            return;
        }

        var services = httpContext.RequestServices;
        var resolved = await services.GetRequiredService<ITenantResolver<RouteTenant>>().ResolveAsync(httpContext);
        if (!resolved.IsResolved || resolved.TenantInfo is not { } tenant)
        {
            throw new NotFoundException(nameof(Tenant), RouteTenancy.KeyParameter,
                httpContext.GetRouteValue(RouteTenancy.KeyParameter) ?? "");
        }

        services.GetRequiredService<IMultiTenantContextSetter>().MultiTenantContext = resolved;
        services.GetRequiredService<SettlementDbContext>().CurrentTenantId = tenant.TenantId;
        await next(httpContext);
    }
}
