using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PpaSettlement.Data.Entities;

namespace PpaSettlement.Data;

/// <summary>
/// The records of SPEC.md section 2 on SQL Server: one table per record, the column precision and the unique keys the
/// section states, and a foreign key for each field that names another record, on the row's own <c>TenantId</c> and
/// that id together, so a row of one tenant cannot name another tenant's row (rule T1). Every record but
/// <c>Tenant</c> is filtered by <see cref="CurrentTenantId"/> (rule T1).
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
    /// The assembly that holds the migrations and the model snapshot, the project <c>PpaSettlement.Migrations</c>,
    /// named once here for every options builder that sets it: the design-time factory and
    /// <c>UseSettlementSqlServer</c>. This project cannot reference it, since it references this one, so the name is a
    /// string. EF Core loads the assembly only when a migrations service is asked for (applying or listing the
    /// migrations), so a host that never asks, the API and the seed job, runs without it.
    /// </summary>
    public const string MigrationsAssembly = "PpaSettlement.Migrations";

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

    /// <summary>
    /// The save guard (SPEC.md rules I4 and I6, and section 2's <c>Approval</c>: "Never updated or deleted"). Before
    /// anything is sent, a save whose tracked entries update or delete one of these is refused with
    /// <see cref="ImmutableRecordException"/>, naming the record and the rule:
    /// <list type="bullet">
    /// <item>an <c>Approval</c>, a <c>SettlementRun</c>, a <c>SettlementInterval</c> or an <c>Allocation</c>, always;</item>
    /// <item>an <c>Invoice</c>, an <c>InvoiceLine</c> or an <c>InvoiceTaxLine</c> whose invoice is issued: it has an
    /// approval in the database, or one this same save adds. A draft's rows stay writable (rule I4: "Before approval,
    /// the invoicing command may delete its own draft"). A line's invoice is read from both its original and its
    /// current <c>InvoiceId</c>, so a line is not moved out of an issued invoice nor into one.</item>
    /// </list>
    /// <para>
    /// The approval lookup reads past the tenant filter, and only there: a context with no tenant reads no row through
    /// the filter (rule T1), and would let an issued row's change through. It reads only the <c>InvoiceId</c> of the
    /// approvals of the saved entries' own invoice ids, whether each has one, and nothing of another record; the
    /// lookup runs only when the save updates or deletes an invoice row.
    /// </para>
    /// <para>
    /// Its transaction. A command's save runs inside the command frame's transaction, so the lookup and the save's
    /// statements are one transaction at the command's isolation. Any other save (a test's scenario, the database
    /// move's copy job, which only inserts) opens no transaction here: the lookup is one READ COMMITTED read just
    /// before EF Core's own save transaction, and an approval committed between the two is not seen.
    /// </para>
    /// <para>
    /// What it does not see: writes that do not pass the change tracker, <c>ExecuteDelete</c>, <c>ExecuteUpdate</c> and
    /// raw SQL. The code's only such writes are the invoicing command's three deletes of the month's draft, its tax
    /// lines, lines and invoice, which its own check keeps to a draft; a draft approved while they run fails at the
    /// approval's foreign key to it, and the command writes nothing.
    /// </para>
    /// </summary>
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        var changes = InvoiceRowChanges();
        if (changes.Rows.Count > 0)
        {
            var ids = changes.Rows.Select(r => r.Invoice).Distinct().ToList();
            RefuseIssued(changes, Approvals.IgnoreQueryFilters()
                .Where(a => ids.Contains(a.InvoiceId)).Select(a => a.InvoiceId).ToList());
        }
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    /// <inheritdoc cref="SaveChanges(bool)"/>
    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        var changes = InvoiceRowChanges();
        if (changes.Rows.Count > 0)
        {
            var ids = changes.Rows.Select(r => r.Invoice).Distinct().ToList();
            RefuseIssued(changes, await Approvals.IgnoreQueryFilters()
                .Where(a => ids.Contains(a.InvoiceId)).Select(a => a.InvoiceId).ToListAsync(cancellationToken));
        }
        return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>The records never updated or deleted, whatever their state, with the rule that says so.</summary>
    private static readonly Dictionary<Type, string> NeverChanged = new()
    {
        [typeof(Approval)] = "rule I4: an approval is never updated or deleted",
        [typeof(SettlementRun)] = "rule I6: a run, its intervals and its allocations are written once",
        [typeof(SettlementInterval)] = "rule I6: a run, its intervals and its allocations are written once",
        [typeof(Allocation)] = "rule I6: a run, its intervals and its allocations are written once",
    };

    private const string IssuedInvoiceRule = "rule I4: an issued invoice, its lines and its tax lines never change";

    /// <summary>
    /// The save's updates and deletes of invoice rows, each with its invoice's id, and the invoices this save approves;
    /// an update or delete of a record never changed is refused here, before any lookup.
    /// </summary>
    private (List<(EntityEntry Entry, Guid Invoice)> Rows, List<Guid> Approved) InvoiceRowChanges()
    {
        var rows = new List<(EntityEntry Entry, Guid Invoice)>();
        var approved = new List<Guid>();
        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State == EntityState.Added && entry.Entity is Approval approval)
            {
                approved.Add(approval.InvoiceId);
                continue;
            }
            if (entry.State is not (EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }
            if (NeverChanged.TryGetValue(entry.Metadata.ClrType, out var rule))
            {
                throw new ImmutableRecordException(entry.Metadata.ClrType.Name, rule);
            }
            switch (entry.Entity)
            {
                case Invoice invoice:
                    rows.Add((entry, invoice.Id));
                    break;
                case InvoiceLine or InvoiceTaxLine:
                    var invoiceId = entry.Property(nameof(InvoiceLine.InvoiceId));
                    rows.Add((entry, (Guid)invoiceId.OriginalValue!));
                    rows.Add((entry, (Guid)invoiceId.CurrentValue!));
                    break;
            }
        }
        return (rows, approved);
    }

    /// <summary>
    /// Refuses the save when one of its invoice rows' invoices is issued: approved in the database
    /// (<paramref name="approvedBefore"/>, the lookup's answer) or by this save.
    /// </summary>
    private static void RefuseIssued(
        (List<(EntityEntry Entry, Guid Invoice)> Rows, List<Guid> Approved) changes, List<Guid> approvedBefore)
    {
        var issued = approvedBefore.Concat(changes.Approved).ToHashSet();
        foreach (var (entry, invoice) in changes.Rows)
        {
            if (issued.Contains(invoice))
            {
                throw new ImmutableRecordException(entry.Metadata.ClrType.Name, IssuedInvoiceRule);
            }
        }
    }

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
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            References<Customer, Tenant>(e, x => x.TenantId);
        });

        modelBuilder.Entity<Plant>(e =>
        {
            e.Property(x => x.Code).HasMaxLength(KeyLength);
            e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            References<Plant, Tenant>(e, x => x.TenantId);
        });

        modelBuilder.Entity<Contract>(e =>
        {
            e.Property(x => x.PpaUnitPriceYenPerKwh).HasPrecision(UnitPricePrecision, UnitPriceScale);
            e.Property(x => x.TopUpUnitPriceYenPerKwh).HasPrecision(UnitPricePrecision, UnitPriceScale);
            e.ToTable(t => t.HasCheckConstraint("CK_Contracts_RemainderSite", RemainderSiteCheck));
            e.HasIndex(x => x.CustomerId).IsUnique();
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            References<Contract, Tenant>(e, x => x.TenantId);
            ReferencesInTenant<Contract, Customer>(e, x => new { x.TenantId, x.CustomerId });
            ReferencesInTenant<Contract, Plant>(e, x => new { x.TenantId, x.PlantId });
            // The designated site is one of the contract's own sites: the key pairs the contract's Id with the site's
            // ContractId, so it holds the tenant too, through the site's own key to its contract. The contract's Id is
            // in this foreign key, which by EF Core's convention would stop it being generated on add; it is generated
            // as every other record's Id is.
            e.Property(x => x.Id).ValueGeneratedOnAdd();
            e.HasOne<Site>().WithMany()
                .HasForeignKey(x => new { x.Id, x.RemainderSiteId })
                .HasPrincipalKey(x => new { x.ContractId, x.Id })
                .OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<Site>(e =>
        {
            e.Property(x => x.Code).HasMaxLength(KeyLength);
            e.HasIndex(x => new { x.ContractId, x.Code }).IsUnique();
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            e.HasAlternateKey(x => new { x.ContractId, x.Id });
            References<Site, Tenant>(e, x => x.TenantId);
            ReferencesInTenant<Site, Contract>(e, x => new { x.TenantId, x.ContractId });
        });

        modelBuilder.Entity<FixedRatio>(e =>
        {
            e.Property(x => x.Ratio).HasPrecision(RatioPrecision, RatioScale);
            e.HasIndex(x => new { x.SiteId, x.BillingMonth }).IsUnique();
            References<FixedRatio, Tenant>(e, x => x.TenantId);
            ReferencesInTenant<FixedRatio, Site>(e, x => new { x.TenantId, x.SiteId });
        });

        modelBuilder.Entity<GenerationReading>(e =>
        {
            e.HasIndex(x => new { x.PlantId, x.IntervalStartUtc, x.Version }).IsUnique();
            References<GenerationReading, Tenant>(e, x => x.TenantId);
            ReferencesInTenant<GenerationReading, Plant>(e, x => new { x.TenantId, x.PlantId });
        });

        modelBuilder.Entity<ConsumptionReading>(e =>
        {
            e.HasIndex(x => new { x.SiteId, x.IntervalStartUtc, x.Version }).IsUnique();
            References<ConsumptionReading, Tenant>(e, x => x.TenantId);
            ReferencesInTenant<ConsumptionReading, Site>(e, x => new { x.TenantId, x.SiteId });
        });

        modelBuilder.Entity<SettlementRun>(e =>
        {
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            References<SettlementRun, Tenant>(e, x => x.TenantId);
            ReferencesInTenant<SettlementRun, Customer>(e, x => new { x.TenantId, x.CustomerId });
        });

        modelBuilder.Entity<SettlementInterval>(e =>
        {
            e.HasIndex(x => new { x.SettlementRunId, x.IntervalStartUtc }).IsUnique();
            References<SettlementInterval, Tenant>(e, x => x.TenantId);
            ReferencesInTenant<SettlementInterval, SettlementRun>(e, x => new { x.TenantId, x.SettlementRunId });
        });

        modelBuilder.Entity<Allocation>(e =>
        {
            e.HasIndex(x => new { x.SettlementRunId, x.SiteId, x.IntervalStartUtc }).IsUnique();
            References<Allocation, Tenant>(e, x => x.TenantId);
            ReferencesInTenant<Allocation, SettlementRun>(e, x => new { x.TenantId, x.SettlementRunId });
            ReferencesInTenant<Allocation, Site>(e, x => new { x.TenantId, x.SiteId });
        });

        modelBuilder.Entity<Invoice>(e =>
        {
            e.Property(x => x.Number).HasMaxLength(InvoiceNumberLength);
            e.Property(x => x.TotalYen).HasPrecision(YenPrecision, YenScale);
            e.HasIndex(x => new { x.TenantId, x.Number }).IsUnique();
            e.HasAlternateKey(x => new { x.TenantId, x.Id });
            // Rule I5: at most one invoice corrects any one invoice, so the chain cannot branch. An invoice's id is
            // unique across tenants, and the key to the corrected invoice keeps it within the tenant, so the column
            // alone is the key; only where it is set, since most invoices correct nothing.
            e.HasIndex(x => x.CorrectsInvoiceId).IsUnique();
            References<Invoice, Tenant>(e, x => x.TenantId);
            ReferencesInTenant<Invoice, Customer>(e, x => new { x.TenantId, x.CustomerId });
            ReferencesInTenant<Invoice, SettlementRun>(e, x => new { x.TenantId, x.SettlementRunId });
            ReferencesInTenant<Invoice, Invoice>(e, x => new { x.TenantId, x.CorrectsInvoiceId });
        });

        modelBuilder.Entity<InvoiceLine>(e =>
        {
            e.Property(x => x.UnitPriceYenPerKwh).HasPrecision(UnitPricePrecision, UnitPriceScale);
            e.Property(x => x.AmountYen).HasPrecision(YenPrecision, YenScale);
            e.HasIndex(x => new { x.InvoiceId, x.SiteId, x.Kind }).IsUnique();
            References<InvoiceLine, Tenant>(e, x => x.TenantId);
            ReferencesInTenant<InvoiceLine, Invoice>(e, x => new { x.TenantId, x.InvoiceId });
            ReferencesInTenant<InvoiceLine, Site>(e, x => new { x.TenantId, x.SiteId });
        });

        modelBuilder.Entity<InvoiceTaxLine>(e =>
        {
            e.Property(x => x.TaxableAmountYen).HasPrecision(YenPrecision, YenScale);
            e.Property(x => x.TaxYen).HasPrecision(YenPrecision, YenScale);
            e.HasIndex(x => new { x.InvoiceId, x.TaxRatePercent }).IsUnique();
            References<InvoiceTaxLine, Tenant>(e, x => x.TenantId);
            ReferencesInTenant<InvoiceTaxLine, Invoice>(e, x => new { x.TenantId, x.InvoiceId });
        });

        modelBuilder.Entity<Approval>(e =>
        {
            e.HasIndex(x => x.InvoiceId).IsUnique();
            References<Approval, Tenant>(e, x => x.TenantId);
            ReferencesInTenant<Approval, Invoice>(e, x => new { x.TenantId, x.InvoiceId });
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
    /// A foreign key from <paramref name="key"/> to <typeparamref name="TPrincipal"/>'s <c>Id</c>, with no navigation:
    /// a row's own <c>TenantId</c> to its <c>Tenant</c>. Nothing is deleted by cascade: each record is deleted only by its
    /// own writer (rule R2).
    /// </summary>
    private static void References<TDependent, TPrincipal>(
        EntityTypeBuilder<TDependent> entity, Expression<Func<TDependent, object?>> key)
        where TDependent : class
        where TPrincipal : class
        => entity.HasOne<TPrincipal>().WithMany().HasForeignKey(key).OnDelete(DeleteBehavior.NoAction);

    /// <summary>
    /// A reference between two tenant-owned records (rule T1): a foreign key from the row's own <c>TenantId</c> and
    /// <paramref name="key"/>'s id to <typeparamref name="TPrincipal"/>'s (<c>TenantId</c>, <c>Id</c>), with no
    /// navigation, so the database refuses a row of one tenant that names another tenant's row, whatever code writes
    /// it. Nothing is deleted by cascade (rule R2).
    /// </summary>
    private static void ReferencesInTenant<TDependent, TPrincipal>(
        EntityTypeBuilder<TDependent> entity, Expression<Func<TDependent, object?>> key)
        where TDependent : class
        where TPrincipal : class
        => entity.HasOne<TPrincipal>().WithMany()
            .HasForeignKey(key)
            .HasPrincipalKey(nameof(Customer.TenantId), nameof(Customer.Id))
            .OnDelete(DeleteBehavior.NoAction);
}
