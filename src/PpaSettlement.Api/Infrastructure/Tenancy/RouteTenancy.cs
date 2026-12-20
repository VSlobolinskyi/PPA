using Finbuckle.MultiTenant.Abstractions;
using Finbuckle.MultiTenant.Extensions;
using Microsoft.AspNetCore.Routing.Patterns;
using PpaSettlement.Api.Infrastructure.Pipeline;
using PpaSettlement.Data;
using PpaSettlement.Data.Entities;
using PpaSettlement.Data.Resilience;

namespace PpaSettlement.Api.Infrastructure.Tenancy;

/// <summary>
/// The tenant a request names in its route (rule T1). A tenant route is one whose pattern starts <c>/t/{key}/</c>;
/// for it, Finbuckle.MultiTenant's resolver reads <c>{key}</c> from the matched route, <see cref="TenantStore"/>
/// finds the tenant with exactly that key among those <see cref="TenantDirectory"/> keeps once a load has found them,
/// and <see cref="TenantScopeMiddleware"/> scopes the request's database context to it, or answers 404 when no tenant
/// has the key. Every other route is left alone.
/// </summary>
public static class RouteTenancy
{
    /// <summary>The first segment of every tenant route, <c>/t/{key}/...</c>.</summary>
    public const string Prefix = "t";

    /// <summary>The route parameter that names the tenant, the second segment of a tenant route.</summary>
    public const string KeyParameter = "key";

    /// <summary>
    /// The services: the strategy reading the route's key, the tenants' directory (kept for the process once a load
    /// has found them, loaded again until then), and the store answering from it.
    /// </summary>
    public static IServiceCollection AddRouteTenancy(this IServiceCollection services)
    {
        services.AddSingleton(provider => new TenantDirectory(
            TenantDirectory.FromDatabase(provider.GetRequiredService<IServiceScopeFactory>()),
            provider.GetRequiredService<RetryPolicy>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<ILogger<TenantDirectory>>()));
        services.AddMultiTenant<RouteTenant>()
            .WithDelegateStrategy<HttpContext, RouteTenant>(httpContext =>
                Task.FromResult(httpContext.GetRouteValue(KeyParameter) as string))
            .WithStore<TenantStore>(ServiceLifetime.Singleton);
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
/// The tenants, answered from <see cref="TenantDirectory"/>'s latest load (<c>Tenant</c> has no tenant filter), which
/// <see cref="TenantScopeMiddleware"/> has waited for before the resolver asks: a request reads the tenants once, an
/// empty table included. Only when no load has succeeded yet does the store wait for one itself. A key matches only
/// exactly (ordinally). Read-only: the seed job is the tenants' one writer (rule R2), so every write is refused.
/// </summary>
public sealed class TenantStore(TenantDirectory directory) : IMultiTenantStore<RouteTenant>
{
    public async Task<RouteTenant?> GetByIdentifierAsync(string identifier) =>
        (await TenantsAsync()).GetValueOrDefault(identifier);

    public async Task<RouteTenant?> GetAsync(string id) =>
        Guid.TryParse(id, out var tenantId)
            ? (await TenantsAsync()).Values.SingleOrDefault(t => t.TenantId == tenantId)
            : null;

    public async Task<IEnumerable<RouteTenant>> GetAllAsync() => await OrderedAsync();

    public async Task<IEnumerable<RouteTenant>> GetAllAsync(int take, int skip) =>
        (await OrderedAsync()).Skip(skip).Take(take).ToList();

    private async ValueTask<IReadOnlyDictionary<string, RouteTenant>> TenantsAsync() =>
        directory.Latest ?? await directory.GetAsync(CancellationToken.None);

    private async Task<List<RouteTenant>> OrderedAsync() =>
        (await TenantsAsync()).Values
            .OrderBy(t => t.Identifier, StringComparer.Ordinal)
            .ToList();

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
        // A data route's database work ends within one budget for the whole request (rule R4): each operation's
        // retries stop when it is spent, and the request waits for the tenants' load, which runs under a budget of its
        // own, only until then.
        var budget = services.GetRequiredService<RetryPolicy>().Budget;
        using var deadline = DatabaseDeadline.Begin(services.GetRequiredService<TimeProvider>().GetUtcNow() + budget);

        // The tenants are loaded here, before the resolver asks the store, so a load that fails (the database waking)
        // reaches the exception handler as itself. Finbuckle.MultiTenant's resolver swallows a store's exception and
        // resolves no tenant, which this middleware would answer as a key no tenant has.
        await services.GetRequiredService<TenantDirectory>().GetAsync(httpContext.RequestAborted);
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
