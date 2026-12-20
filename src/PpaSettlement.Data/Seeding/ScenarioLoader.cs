using Microsoft.Extensions.DependencyInjection;
using PpaSettlement.Data.Entities;
using PpaSettlement.Data.Resilience;

namespace PpaSettlement.Data.Seeding;

/// <summary>
/// A scenario (SPEC.md section 2, "A scenario"): a test's loader, which writes one seeded tenant's configuration under a
/// given tenant and runs its chain there, through the seed's own code (<see cref="ReferenceDataSeed"/>'s writer of
/// reference rows and <see cref="SeedChain"/>'s chain) but without the seed's lock and its empty-database check. Only
/// tests use it; it is here because it runs the seed job's code, which lives here.
/// </summary>
public static class ScenarioLoader
{
    /// <summary>
    /// Copies the configuration of the seeded tenant <paramref name="seededTenantKey"/> (<see cref="ReferenceDataSeed.Build"/>)
    /// under <paramref name="tenantId"/>, then runs that copy's chain, and returns the rows it wrote.
    /// <list type="bullet">
    /// <item>The copies: the customer, the plant, the contract, the sites and the fixed ratios, each with a new id,
    /// <c>TenantId</c> <paramref name="tenantId"/>, and every code the scenario's name, a hyphen and the seeded code
    /// (<c>t3-C01</c>), so it collides with no code of the tenant's own (codes are unique per tenant) and the sites keep
    /// their order by code (rule E4's ties). Prices, tax rate, remainder mode and ratios are the seeded ones, and the
    /// designated site is the copy of the seeded one. No <c>Tenant</c> is written.</item>
    /// <item>They are written in one transaction of their own, at READ COMMITTED as the seed's, inside the context's
    /// execution strategy. No application lock is taken: only new rows of <paramref name="tenantId"/> are inserted,
    /// so no lock is held on another tenant's rows. An attempt whose commit reached the server although its answer was
    /// lost is run again with new ids and fails on the codes it already wrote.</item>
    /// <item>The chain: the seed's readings, settlement, invoice and approval, then its corrected reading and the
    /// correction's run, invoice and approval, each command sent on its own under <paramref name="tenantId"/>, as the
    /// seed sends them. A command's typed error throws <see cref="SeedStepFailedException"/> naming the scenario.</item>
    /// </list>
    /// <paramref name="scopes"/> gives a scope per write, holding a <see cref="SettlementDbContext"/> and the commands
    /// (<see cref="Commands.CommandRegistration.AddSettlementCommands"/>).
    /// </summary>
    public static async Task<ReferenceData> LoadAsync(IServiceScopeFactory scopes, Guid tenantId,
        string seededTenantKey, string name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scopes);
        ArgumentException.ThrowIfNullOrWhiteSpace(seededTenantKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        ReferenceData copy;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<SettlementDbContext>();
            copy = await RetriableUnit.RunAsync(context, async ct =>
            {
                var rows = Copy(ReferenceDataSeed.Build(), seededTenantKey, tenantId, name);
                await using var transaction = await context.Database.BeginTransactionAsync(ct);
                await ReferenceDataSeed.WriteAsync(context, rows, ct);
                await transaction.CommitAsync(ct);
                return rows;
            }, cancellationToken);
        }

        var customer = copy.Customers.Single();
        var plant = copy.Plants.Single();
        var sites = copy.Sites.OrderBy(s => s.Code, StringComparer.Ordinal).ToList();
        var corrected = sites.Single(s => s.Code == Prefixed(name, SeedChain.CorrectedSiteCode));
        await SeedChain.RunChainAsync(scopes, tenantId, name, customer.Id, plant.Id, sites.Select(s => s.Id).ToList(),
            corrected.Id, onStep: null, cancellationToken);
        return copy;
    }

    /// <summary>The seeded tenant's configuration as new rows of <paramref name="tenantId"/>, codes prefixed.</summary>
    private static ReferenceData Copy(ReferenceData data, string seededTenantKey, Guid tenantId, string name)
    {
        // Which seeded configuration to copy: data, never a rule.
        var seeded = data.Tenants.SingleOrDefault(t => t.Key == seededTenantKey)
            ?? throw new ArgumentException($"The seed has no tenant {seededTenantKey}.", nameof(seededTenantKey));
        var (customer, plant, sites) = SeedChain.TenantRows(data, seeded.Id);
        var contract = data.Contracts.Single(c => c.CustomerId == customer.Id);

        var copy = new ReferenceData();
        var customerCopy = new Customer
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Code = Prefixed(name, customer.Code),
            Name = customer.Name,
        };
        var plantCopy = new Plant { Id = Guid.NewGuid(), TenantId = tenantId, Code = Prefixed(name, plant.Code) };
        var contractCopy = new Contract
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            CustomerId = customerCopy.Id,
            PlantId = plantCopy.Id,
            PpaUnitPriceYenPerKwh = contract.PpaUnitPriceYenPerKwh,
            TopUpUnitPriceYenPerKwh = contract.TopUpUnitPriceYenPerKwh,
            TaxRatePercent = contract.TaxRatePercent,
            RemainderMode = contract.RemainderMode,
        };
        var siteCopies = sites.ToDictionary(s => s.Id, s => new Site
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ContractId = contractCopy.Id,
            Code = Prefixed(name, s.Code),
            Name = s.Name,
        });
        contractCopy.RemainderSiteId = contract.RemainderSiteId is { } designated ? siteCopies[designated].Id : null;

        copy.Customers.Add(customerCopy);
        copy.Plants.Add(plantCopy);
        copy.Contracts.Add(contractCopy);
        copy.Sites.AddRange(sites.Select(s => siteCopies[s.Id]));
        copy.FixedRatios.AddRange(data.FixedRatios.Where(r => siteCopies.ContainsKey(r.SiteId)).Select(r => new FixedRatio
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            SiteId = siteCopies[r.SiteId].Id,
            BillingMonth = r.BillingMonth,
            Ratio = r.Ratio,
        }));
        return copy;
    }

    private static string Prefixed(string name, string code) => $"{name}-{code}";
}
