using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PpaSettlement.Core;
using PpaSettlement.Data.Entities;
using PpaSettlement.Data.Resilience;

namespace PpaSettlement.Data.Seeding;

/// <summary>What a run of <see cref="ReferenceDataSeed.RunAsync"/> did.</summary>
public enum SeedResult
{
    /// <summary>The database held no tenant, and the reference data was written.</summary>
    Written,

    /// <summary>The database already held a tenant, and nothing was written.</summary>
    TenantExists,
}

/// <summary>
/// The seed job's reference data (SPEC.md section 2, "The seed job"): the two tenants, each with one customer, one
/// plant and one contract covering three sites, S01, S02 and S03, for the billing month 2026-11. Tenant A's contract
/// has no fixed ratios and <c>LargestRemainder</c> (section 9.1); tenant B's has November 2026's ratios S01 0.50,
/// S02 0.30, S03 0.20 and <c>DesignatedSite</c> on S01 (section 9.2), so the tenants differ by configuration only
/// (rule T3). Every name and number is synthetic, and the registration numbers start with 0 (rule I7). The ids are
/// fixed, so each run writes the same rows.
/// </summary>
public static class ReferenceDataSeed
{
    /// <summary>The billing month the fixed ratios are for: the first day of November 2026 in JST (rule H2).</summary>
    public static readonly DateOnly BillingMonth = new(2026, 11, 1);

    /// <summary>
    /// The name of the database's application lock (<c>sp_getapplock</c>) that a run holds from before its
    /// empty-database check to the end of its transaction, so two runs at once cannot both find the database empty.
    /// </summary>
    public const string LockResource = "PpaSettlement.ReferenceDataSeed";

    /// <summary>How long a run waits for another run's lock before it fails, writing nothing.</summary>
    public static readonly TimeSpan DefaultLockTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Writes the reference data, once, in one transaction, on a migrated database that holds no tenant; on one that
    /// already holds a tenant it writes nothing and says so. The seed job's console and the integration tests' fixture
    /// both run it; nothing else but a test's scenario (<see cref="ScenarioLoader"/>) writes reference data (rule R2).
    /// A run waits at most
    /// <see cref="DefaultLockTimeout"/> for another run to finish.
    /// </summary>
    public static Task<SeedResult> RunAsync(SettlementDbContext context, CancellationToken cancellationToken) =>
        RunAsync(context, DefaultLockTimeout, cancellationToken);

    /// <summary>
    /// <see cref="RunAsync(SettlementDbContext, CancellationToken)"/>, waiting at most <paramref name="lockTimeout"/>
    /// for the lock. Before its empty-database check the run takes the exclusive application lock
    /// <see cref="LockResource"/>, owned by its transaction: a second run started at the same time waits for the first
    /// to commit, then finds its tenants and writes nothing. A lock not granted in time throws
    /// <see cref="SeedLockTimeoutException"/>, and nothing is written.
    /// </summary>
    /// <remarks>
    /// The transaction is one <see cref="RetriableUnit"/>: under a retrying strategy a transient failure (the database
    /// waking) rolls the attempt back and runs it again from the start, lock included. An attempt whose commit reached
    /// the server although its answer was lost is retried too; the retry then takes the lock, finds the tenants the
    /// first attempt wrote, and writes nothing.
    /// </remarks>
    public static Task<SeedResult> RunAsync(
        SettlementDbContext context, TimeSpan lockTimeout, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(lockTimeout, TimeSpan.Zero);
        return RetriableUnit.RunAsync(context, ct => RunOnceAsync(context, lockTimeout, ct), cancellationToken);
    }

    private static async Task<SeedResult> RunOnceAsync(
        SettlementDbContext context, TimeSpan lockTimeout, CancellationToken cancellationToken)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await TakeLockAsync(context, lockTimeout, cancellationToken);
        if (await context.Tenants.AnyAsync(cancellationToken))
        {
            return SeedResult.TenantExists;
        }
        await WriteAsync(context, Build(), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return SeedResult.Written;
    }

    /// <summary>
    /// Writes <paramref name="data"/>'s rows on <paramref name="context"/>, inside the caller's transaction: the one
    /// writer of reference rows, which the seed runs after its lock and its empty-database check and a scenario
    /// (<see cref="ScenarioLoader"/>) runs without either. Each contract keeps the remainder mode and designated site
    /// it was built with; while the rows are written its objects carry another mode for a moment, so a retried attempt
    /// builds its rows again rather than reuse them.
    /// </summary>
    internal static async Task WriteAsync(
        SettlementDbContext context, ReferenceData data, CancellationToken cancellationToken)
    {
        // A contract names its designated site and a site names its contract, a cycle no single save can order. The
        // contracts go in first with no designated site, so as LargestRemainder, the one mode the database takes
        // without a site (CK_Contracts_RemainderSite); then the sites; then each contract's mode and site together.
        var configured = data.Contracts.Select(c => (Contract: c, c.RemainderMode, c.RemainderSiteId)).ToList();
        foreach (var contract in data.Contracts)
        {
            contract.RemainderMode = RemainderMode.LargestRemainder;
            contract.RemainderSiteId = null;
        }
        context.Tenants.AddRange(data.Tenants);
        context.Customers.AddRange(data.Customers);
        context.Plants.AddRange(data.Plants);
        context.Contracts.AddRange(data.Contracts);
        await context.SaveChangesAsync(cancellationToken);

        context.Sites.AddRange(data.Sites);
        context.FixedRatios.AddRange(data.FixedRatios);
        await context.SaveChangesAsync(cancellationToken);

        foreach (var (contract, mode, site) in configured)
        {
            contract.RemainderMode = mode;
            contract.RemainderSiteId = site;
        }
        await context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Takes <see cref="LockResource"/> in exclusive mode for the current transaction, waiting at most
    /// <paramref name="lockTimeout"/>. The command's own timeout is raised above the lock's for this one call, so the
    /// wait ends with the lock's answer rather than the command's timeout.
    /// </summary>
    private static async Task TakeLockAsync(
        SettlementDbContext context, TimeSpan lockTimeout, CancellationToken cancellationToken)
    {
        var milliseconds = (int)Math.Min(lockTimeout.TotalMilliseconds, int.MaxValue / 2);
        var result = new SqlParameter("@result", SqlDbType.Int) { Direction = ParameterDirection.Output };
        var commandTimeout = context.Database.GetCommandTimeout();
        context.Database.SetCommandTimeout(TimeSpan.FromMilliseconds(milliseconds) + TimeSpan.FromSeconds(30));
        try
        {
            await context.Database.ExecuteSqlRawAsync(
                "EXEC @result = sp_getapplock @Resource = @resource, @LockMode = N'Exclusive', " +
                "@LockOwner = N'Transaction', @LockTimeout = @timeout;",
                [
                    result,
                    new SqlParameter("@resource", SqlDbType.NVarChar, 255) { Value = LockResource },
                    new SqlParameter("@timeout", SqlDbType.Int) { Value = milliseconds },
                ],
                cancellationToken);
        }
        finally
        {
            context.Database.SetCommandTimeout(commandTimeout);
        }

        // 0 granted at once, 1 granted after a wait; -1 timed out, -2 cancelled, -3 chosen as a deadlock victim, -999
        // a parameter or call error (sp_getapplock's documented return codes).
        var code = (int)result.Value;
        if (code == -1)
        {
            throw new SeedLockTimeoutException(
                $"The seed's database lock {LockResource} was not granted within {lockTimeout.TotalSeconds:0.###} s: " +
                "another run holds it. Nothing was written.");
        }
        if (code < 0)
        {
            throw new SeedLockNotGrantedException(
                $"The seed's database lock {LockResource} was not granted (sp_getapplock returned {code}). " +
                "Nothing was written.");
        }
    }

    /// <summary>
    /// The reference data as new, unsaved rows, each contract with its designated site set: what
    /// <see cref="RunAsync"/> writes.
    /// </summary>
    public static ReferenceData Build()
    {
        var data = new ReferenceData();
        AddTenant(data, number: 1, key: "tenant-a", RemainderMode.LargestRemainder, ratios: null);
        AddTenant(data, number: 2, key: "tenant-b", RemainderMode.DesignatedSite, ratios: [0.50m, 0.30m, 0.20m]);
        return data;
    }

    private static void AddTenant(ReferenceData data, int number, string key, RemainderMode mode, decimal[]? ratios)
    {
        var letter = (char)('A' + number - 1);
        var tenant = new Tenant
        {
            Id = SeedId(number, Row.Tenant, 1),
            Key = key,
            LegalName = $"Example Retail {letter} (synthetic)",
            RegistrationNumber = $"T{number:D13}",
        };
        var customer = new Customer
        {
            Id = SeedId(number, Row.Customer, 1),
            TenantId = tenant.Id,
            Code = "C01",
            Name = $"Sample Buyer {letter} (synthetic)",
        };
        var plant = new Plant { Id = SeedId(number, Row.Plant, 1), TenantId = tenant.Id, Code = "P01" };
        var contract = new Contract
        {
            Id = SeedId(number, Row.Contract, 1),
            TenantId = tenant.Id,
            CustomerId = customer.Id,
            PlantId = plant.Id,
            PpaUnitPriceYenPerKwh = 18.40m,
            TopUpUnitPriceYenPerKwh = 24.85m,
            TaxRatePercent = 10,
            RemainderMode = mode,
        };
        var sites = Enumerable.Range(1, 3).Select(i => new Site
        {
            Id = SeedId(number, Row.Site, i),
            TenantId = tenant.Id,
            ContractId = contract.Id,
            Code = $"S{i:D2}",
            Name = $"Sample Site S{i:D2} (synthetic)",
        }).ToList();
        if (mode == RemainderMode.DesignatedSite)
        {
            contract.RemainderSiteId = sites[0].Id;
        }

        data.Tenants.Add(tenant);
        data.Customers.Add(customer);
        data.Plants.Add(plant);
        data.Contracts.Add(contract);
        data.Sites.AddRange(sites);
        if (ratios is not null)
        {
            data.FixedRatios.AddRange(sites.Select((site, i) => new FixedRatio
            {
                Id = SeedId(number, Row.FixedRatio, i + 1),
                TenantId = tenant.Id,
                SiteId = site.Id,
                BillingMonth = BillingMonth,
                Ratio = ratios[i],
            }));
        }
    }

    private enum Row
    {
        Tenant = 1,
        Customer,
        Plant,
        Contract,
        Site,
        FixedRatio,
    }

    /// <summary>A fixed id: the tenant's number, then the record, then the row's number within it.</summary>
    private static Guid SeedId(int tenant, Row row, int number) =>
        new($"{tenant:x8}-{(int)row:x4}-0000-0000-{number:x12}");
}

/// <summary>
/// The seed's database lock was not granted in time: another run holds it. Deliberately not a
/// <see cref="TimeoutException"/>, which EF Core's SQL Server strategies count as transient: a retrying strategy would
/// run the seed again only to wait behind the same run, and the default one would wrap it as a transient failure.
/// </summary>
public sealed class SeedLockTimeoutException(string message) : Exception(message);

/// <summary>
/// The seed's database lock was refused for another reason than its timeout: <c>sp_getapplock</c> answered it
/// cancelled, chosen as a deadlock victim, or a call error, and nothing was written. Its message names the lock and the
/// procedure's return code only. Not a transient error, so no strategy runs the seed again for it.
/// </summary>
public sealed class SeedLockNotGrantedException(string message) : Exception(message);

/// <summary>The seed job's reference data, as rows not yet written.</summary>
public sealed class ReferenceData
{
    public List<Tenant> Tenants { get; } = [];
    public List<Customer> Customers { get; } = [];
    public List<Plant> Plants { get; } = [];
    public List<Contract> Contracts { get; } = [];
    public List<Site> Sites { get; } = [];
    public List<FixedRatio> FixedRatios { get; } = [];
}
