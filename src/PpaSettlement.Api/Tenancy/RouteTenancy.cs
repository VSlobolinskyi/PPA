using Finbuckle.MultiTenant.Abstractions;
using Finbuckle.MultiTenant.AspNetCore.Extensions;
using Finbuckle.MultiTenant.Extensions;
using Microsoft.EntityFrameworkCore;
using PpaSettlement.Data;

namespace PpaSettlement.Api.Tenancy;

/// <summary>
/// The tenant a request names in its route (rule T1): Finbuckle.MultiTenant reads the <c>{key}</c> segment of
/// <c>/t/{key}/</c>, <see cref="TenantStore"/> finds the <c>Tenant</c> row with that key, and
/// <see cref="TenantScopeMiddleware"/> scopes the request's database context to it, or answers 404 when no tenant has
/// the key.
/// </summary>
public static class RouteTenancy
{
    /// <summary>The route parameter that names the tenant: <c>/t/{key}/...</c>.</summary>
    public const string KeyParameter = "key";

    /// <summary>
    /// The services: the route strategy and the store, scoped so the store shares the request's context. A route
    /// without <c>{key}</c> bypasses resolution, so it never makes the store or a database context (<c>/health</c>).
    /// </summary>
    public static IServiceCollection AddRouteTenancy(this IServiceCollection services)
    {
        services.AddMultiTenant<RouteTenant>()
            .WithRouteStrategy(KeyParameter, false)
            .WithStore<TenantStore>(ServiceLifetime.Scoped)
            .BypassWhen(options => options.Predicate = httpContext => httpContext.GetRouteValue(KeyParameter) is null);
        return services;
    }

    /// <summary>
    /// The middleware, after routing has matched an endpoint and set its route values: the tenant is resolved, then the
    /// request's context is scoped to it.
    /// </summary>
    public static IApplicationBuilder UseRouteTenancy(this IApplicationBuilder app) =>
        app.UseMultiTenant().UseMiddleware<TenantScopeMiddleware>();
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
/// (<c>Tenant</c> has no tenant filter). Read-only: the seed job is the tenants' one writer (rule R2), so every write
/// is refused.
/// </summary>
public sealed class TenantStore(SettlementDbContext context) : IMultiTenantStore<RouteTenant>
{
    public async Task<RouteTenant?> GetByIdentifierAsync(string identifier) =>
        await context.Tenants.AsNoTracking()
            .Where(t => t.Key == identifier)
            .Select(t => new RouteTenant(t.Id, t.Key))
            .SingleOrDefaultAsync();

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
/// For a route that carries <c>{key}</c>: when no tenant has the key, answers 404 problem details, the pipeline's
/// shape for a missing record, and runs nothing further; otherwise sets the request's
/// <see cref="SettlementDbContext.CurrentTenantId"/> to the tenant's id, on the same scoped context the handler gets.
/// A route without <c>{key}</c> passes untouched and resolves no context.
/// </summary>
public sealed class TenantScopeMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext httpContext)
    {
        if (httpContext.GetRouteValue(RouteTenancy.KeyParameter) is null)
        {
            await next(httpContext);
            return;
        }

        if (httpContext.GetTenantInfo<RouteTenant>() is not { } tenant)
        {
            await TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, detail: "No tenant has this key.")
                .ExecuteAsync(httpContext);
            return;
        }

        httpContext.RequestServices.GetRequiredService<SettlementDbContext>().CurrentTenantId = tenant.TenantId;
        await next(httpContext);
    }
}
