using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace PpaSettlement.Data;

/// <summary>
/// The records of SPEC.md section 2 on SQL Server: one table per record, the column precision and the unique keys the
/// section states, and a foreign key for each field that names another record. Every record but <c>Tenant</c> is
/// filtered by <see cref="CurrentTenantId"/> (rule T1).
/// </summary>
public sealed class SettlementDbContext(DbContextOptions<SettlementDbContext> options) : DbContext(options)
{
    /// <summary>
    /// The length of the tenant key and the codes, strings that are unique keys. SQL Server cannot index
    /// <c>nvarchar(max)</c>, so the strings in a unique key need a length; section 2 states none, and the strings in no
    /// unique key stay unbounded.
    /// </summary>
    public const int KeyLength = 64;

    /// <summary>
    /// The length of <c>Invoice.Number</c>, <c>&lt;tenant key&gt;-&lt;yyyyMM&gt;-&lt;customer code&gt;-&lt;n&gt;</c> (SPEC.md
    /// section 2): a key and a code of up to <see cref="KeyLength"/> each, the six-digit month, the sequence's at most
    /// ten digits (an <c>int</c>), and three hyphens: 147.
    /// </summary>
    public const int InvoiceNumberLength = KeyLength + 1 + 6 + 1 + KeyLength + 1 + 10;

    /// <summary>
    /// <c>Contract.RemainderSiteId</c> is set exactly when the mode is <c>DesignatedSite</c> (SPEC.md section 2), whose
    /// stored number is 1; <c>LargestRemainder</c>'s is 0.
    /// </summary>
    public const string RemainderSiteCheck =
        "([RemainderMode] = 1 AND [RemainderSiteId] IS NOT NULL) OR ([RemainderMode] = 0 AND [RemainderSiteId] IS NULL)";

    /// <summary>
    /// The tenant this context serves (rule T1): every query on a tenant-owned record reads only the rows whose
    /// <c>TenantId</c> is this one, through a global query filter. With no tenant set, such a query reads no row. A
    /// request sets it from the tenant its route names. Writes are not filtered: a writer sets each row's
    /// <c>TenantId</c> itself.
    /// </summary>
    public Guid? CurrentTenantId { get; set; }

    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Plant> Plants => Set<Plant>();
    public DbSet<Contract> Contracts => Set<Contract>();
    public DbSet<Site> Sites => Set<Site>();
    public DbSet<FixedRatio> FixedRatios => Set<FixedRatio>();
    public DbSet<GenerationReading> GenerationReadings => Set<GenerationReading>();
    public DbSet<ConsumptionReading> ConsumptionReadings => Set<ConsumptionReading>();
    public DbSet<SettlementRun> SettlementRuns => Set<SettlementRun>();
    public DbSet<SettlementInterval> SettlementIntervals => Set<SettlementInterval>();
    public DbSet<Allocation> Allocations => Set<Allocation>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<InvoiceLine> InvoiceLines => Set<InvoiceLine>();
    public DbSet<InvoiceTaxLine> InvoiceTaxLines => Set<InvoiceTaxLine>();
    public DbSet<Approval> Approvals => Set<Approval>();

    // Section 2's precision: Wh as bigint (a long's own column type); ratios decimal(7,6); unit prices in yen per kWh
    // decimal(9,4); amounts in yen decimal(18,0).
    private const int RatioPrecision = 7, RatioScale = 6;
    private const int UnitPricePrecision = 9, UnitPriceScale = 4;
    private const int YenPrecision = 18, YenScale = 0;

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Tenant>(e =>
        {
            e.Property(x => x.Key).HasMaxLength(KeyLength);
            e.HasIndex(x => x.Key).IsUnique();
        });

        modelBuilder.Entity<Customer>(e =>
        {
            e.Property(x => x.Code).HasMaxLength(KeyLength);
            e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
            References<Customer, Tenant>(e, x => x.TenantId);
        });

        modelBuilder.Entity<Plant>(e =>
        {
            e.Property(x => x.Code).HasMaxLength(KeyLength);
            e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
            References<Plant, Tenant>(e, x => x.TenantId);
        });

        modelBuilder.Entity<Contract>(e =>
        {
            e.Property(x => x.PpaUnitPriceYenPerKwh).HasPrecision(UnitPricePrecision, UnitPriceScale);
            e.Property(x => x.TopUpUnitPriceYenPerKwh).HasPrecision(UnitPricePrecision, UnitPriceScale);
            e.ToTable(t => t.HasCheckConstraint("CK_Contracts_RemainderSite", RemainderSiteCheck));
            e.HasIndex(x => x.CustomerId).IsUnique();
            References<Contract, Tenant>(e, x => x.TenantId);
            References<Contract, Customer>(e, x => x.CustomerId);
            References<Contract, Plant>(e, x => x.PlantId);
            References<Contract, Site>(e, x => x.RemainderSiteId);
        });

        modelBuilder.Entity<Site>(e =>
        {
            e.Property(x => x.Code).HasMaxLength(KeyLength);
            e.HasIndex(x => new { x.ContractId, x.Code }).IsUnique();
            References<Site, Tenant>(e, x => x.TenantId);
            References<Site, Contract>(e, x => x.ContractId);
        });

        modelBuilder.Entity<FixedRatio>(e =>
        {
            e.Property(x => x.Ratio).HasPrecision(RatioPrecision, RatioScale);
            e.HasIndex(x => new { x.SiteId, x.BillingMonth }).IsUnique();
            References<FixedRatio, Tenant>(e, x => x.TenantId);
            References<FixedRatio, Site>(e, x => x.SiteId);
        });

        modelBuilder.Entity<GenerationReading>(e =>
        {
            e.HasIndex(x => new { x.PlantId, x.IntervalStartUtc, x.Version }).IsUnique();
            References<GenerationReading, Tenant>(e, x => x.TenantId);
            References<GenerationReading, Plant>(e, x => x.PlantId);
        });

        modelBuilder.Entity<ConsumptionReading>(e =>
        {
            e.HasIndex(x => new { x.SiteId, x.IntervalStartUtc, x.Version }).IsUnique();
            References<ConsumptionReading, Tenant>(e, x => x.TenantId);
            References<ConsumptionReading, Site>(e, x => x.SiteId);
        });

        modelBuilder.Entity<SettlementRun>(e =>
        {
            References<SettlementRun, Tenant>(e, x => x.TenantId);
            References<SettlementRun, Customer>(e, x => x.CustomerId);
        });

        modelBuilder.Entity<SettlementInterval>(e =>
        {
            e.HasIndex(x => new { x.SettlementRunId, x.IntervalStartUtc }).IsUnique();
            References<SettlementInterval, Tenant>(e, x => x.TenantId);
            References<SettlementInterval, SettlementRun>(e, x => x.SettlementRunId);
        });

        modelBuilder.Entity<Allocation>(e =>
        {
            e.HasIndex(x => new { x.SettlementRunId, x.SiteId, x.IntervalStartUtc }).IsUnique();
            References<Allocation, Tenant>(e, x => x.TenantId);
            References<Allocation, SettlementRun>(e, x => x.SettlementRunId);
            References<Allocation, Site>(e, x => x.SiteId);
        });

        modelBuilder.Entity<Invoice>(e =>
        {
            e.Property(x => x.Number).HasMaxLength(InvoiceNumberLength);
            e.Property(x => x.TotalYen).HasPrecision(YenPrecision, YenScale);
            e.HasIndex(x => new { x.TenantId, x.Number }).IsUnique();
            References<Invoice, Tenant>(e, x => x.TenantId);
            References<Invoice, Customer>(e, x => x.CustomerId);
            References<Invoice, SettlementRun>(e, x => x.SettlementRunId);
            References<Invoice, Invoice>(e, x => x.CorrectsInvoiceId);
        });

        modelBuilder.Entity<InvoiceLine>(e =>
        {
            e.Property(x => x.UnitPriceYenPerKwh).HasPrecision(UnitPricePrecision, UnitPriceScale);
            e.Property(x => x.AmountYen).HasPrecision(YenPrecision, YenScale);
            e.HasIndex(x => new { x.InvoiceId, x.SiteId, x.Kind }).IsUnique();
            References<InvoiceLine, Tenant>(e, x => x.TenantId);
            References<InvoiceLine, Invoice>(e, x => x.InvoiceId);
            References<InvoiceLine, Site>(e, x => x.SiteId);
        });

        modelBuilder.Entity<InvoiceTaxLine>(e =>
        {
            e.Property(x => x.TaxableAmountYen).HasPrecision(YenPrecision, YenScale);
            e.Property(x => x.TaxYen).HasPrecision(YenPrecision, YenScale);
            e.HasIndex(x => new { x.InvoiceId, x.TaxRatePercent }).IsUnique();
            References<InvoiceTaxLine, Tenant>(e, x => x.TenantId);
            References<InvoiceTaxLine, Invoice>(e, x => x.InvoiceId);
        });

        modelBuilder.Entity<Approval>(e =>
        {
            e.HasIndex(x => x.InvoiceId).IsUnique();
            References<Approval, Tenant>(e, x => x.TenantId);
            References<Approval, Invoice>(e, x => x.InvoiceId);
        });

        FilterByTenant(modelBuilder);
    }

    /// <summary>
    /// Rule T1, in one place: every entity with a <c>TenantId</c> gets the query filter
    /// <c>record =&gt; record.TenantId == CurrentTenantId</c>, so a record added later is filtered too. The filter reads
    /// the property of the context that runs the query, not of this one.
    /// </summary>
    private void FilterByTenant(ModelBuilder modelBuilder)
    {
        var currentTenant = Expression.Property(Expression.Constant(this), nameof(CurrentTenantId));
        foreach (var entity in modelBuilder.Model.GetEntityTypes().ToList())
        {
            if (entity.FindProperty(nameof(Customer.TenantId)) is not { } tenantId || tenantId.ClrType != typeof(Guid))
            {
                continue;
            }
            var record = Expression.Parameter(entity.ClrType, "record");
            var owner = Expression.Convert(Expression.Property(record, nameof(Customer.TenantId)), typeof(Guid?));
            modelBuilder.Entity(entity.ClrType).HasQueryFilter(Expression.Lambda(Expression.Equal(owner, currentTenant), record));
        }
    }

    /// <summary>
    /// A foreign key from <paramref name="key"/> to <typeparamref name="TPrincipal"/>'s <c>Id</c>, with no navigation.
    /// Nothing is deleted by cascade: each record is deleted only by its own writer (rule R2).
    /// </summary>
    private static void References<TDependent, TPrincipal>(
        EntityTypeBuilder<TDependent> entity, Expression<Func<TDependent, object?>> key)
        where TDependent : class
        where TPrincipal : class
        => entity.HasOne<TPrincipal>().WithMany().HasForeignKey(key).OnDelete(DeleteBehavior.NoAction);
}
