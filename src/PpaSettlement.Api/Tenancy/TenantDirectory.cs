using System.Collections.Frozen;
using Microsoft.EntityFrameworkCore;
using PpaSettlement.Data;

namespace PpaSettlement.Api.Tenancy;

/// <summary>
/// Every tenant, read from the <c>Tenant</c> rows once, at the first tenant request, and kept for the process's life,
/// so a lookup (a known key or an unknown one) reads no database after that. The seed job is the tenants' one writer
/// (rule R2) and runs before a new image of the API starts, so a running process never needs a tenant written after its
/// load. A load that fails (the database still waking, say) is not kept: its failure reaches every request that waited
/// on it, and the next request loads again. Concurrent first requests share one load.
/// </summary>
public sealed class TenantDirectory(IServiceScopeFactory scopes)
{
    private readonly Lock _gate = new();
    private Task<FrozenDictionary<string, RouteTenant>>? _load;

    /// <summary>
    /// The tenants by key, compared ordinally: a key matches only exactly, although the column's collation ignores
    /// case and trailing spaces. Loads them first if no load has succeeded yet; <paramref name="cancellationToken"/>
    /// ends this caller's wait, never the shared load.
    /// </summary>
    public async Task<FrozenDictionary<string, RouteTenant>> GetAsync(CancellationToken cancellationToken)
    {
        Task<FrozenDictionary<string, RouteTenant>> load;
        lock (_gate)
        {
            load = _load ??= LoadAsync();
        }
        try
        {
            return await load.WaitAsync(cancellationToken);
        }
        catch when (load.IsFaulted || load.IsCanceled)
        {
            // The failed load is dropped, unless a later one has already replaced it, so the next request loads again.
            lock (_gate)
            {
                if (ReferenceEquals(_load, load))
                {
                    _load = null;
                }
            }
            throw;
        }
    }

    private async Task<FrozenDictionary<string, RouteTenant>> LoadAsync()
    {
        // Yields first, so the load runs outside the lock, and a failure is always the task's, never a throw here.
        await Task.Yield();
        await using var scope = scopes.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<SettlementDbContext>();
        var tenants = await context.Tenants.AsNoTracking()
            .Select(t => new RouteTenant(t.Id, t.Key))
            .ToListAsync();
        return tenants.ToFrozenDictionary(t => t.Identifier, StringComparer.Ordinal);
    }
}
