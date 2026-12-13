using PpaSettlement.Core;

namespace PpaSettlement.Data;

// The records of SPEC.md section 2, in its order, with its property names and C# types. Every record has Id, and
// every record but Tenant carries TenantId (rule T1). The column precision, the unique keys and the foreign keys are
// set in SettlementDbContext. The model conformance test SpecRecordsMatchModel compares these with the section.

/// <summary>A retailer using the service. Writer: the seed job.</summary>
public sealed class Tenant
{
    public Guid Id { get; set; }
    public required string Key { get; set; }
    public required string LegalName { get; set; }
    public required string RegistrationNumber { get; set; }
}

/// <summary>The corporate buyer. Writer: the seed job.</summary>
public sealed class Customer
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public required string Code { get; set; }
    public required string Name { get; set; }
}

/// <summary>The generating plant whose output the contract sells. Writer: the seed job.</summary>
public sealed class Plant
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public required string Code { get; set; }
}

/// <summary>One per customer: one plant, the customer's sites, the prices and the allocation. Writer: the seed job.</summary>
public sealed class Contract
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid CustomerId { get; set; }
    public Guid PlantId { get; set; }
    public decimal PpaUnitPriceYenPerKwh { get; set; }
    public decimal TopUpUnitPriceYenPerKwh { get; set; }
    public int TaxRatePercent { get; set; }
    public RemainderMode RemainderMode { get; set; }
    public Guid? RemainderSiteId { get; set; }
}

/// <summary>A supply point of the customer, covered by the contract. Writer: the seed job.</summary>
public sealed class Site
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid ContractId { get; set; }
    public required string Code { get; set; }
    public required string Name { get; set; }
}

/// <summary>A site's fixed share of the plant's output for one billing month. Writer: the seed job.</summary>
public sealed class FixedRatio
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid SiteId { get; set; }
    public DateOnly BillingMonth { get; set; }
    public decimal Ratio { get; set; }
}

/// <summary>The plant's output in one half-hour; never updated. Writer: the reading command.</summary>
public sealed class GenerationReading
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid PlantId { get; set; }
    public DateTime IntervalStartUtc { get; set; }
    public int Version { get; set; }
    public long EnergyWh { get; set; }
}

/// <summary>A site's consumption in one half-hour; never updated. Writer: the reading command.</summary>
public sealed class ConsumptionReading
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid SiteId { get; set; }
    public DateTime IntervalStartUtc { get; set; }
    public int Version { get; set; }
    public long EnergyWh { get; set; }
}

/// <summary>One computation of one customer's month; never updated. Writer: the settlement command.</summary>
public sealed class SettlementRun
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid CustomerId { get; set; }
    public DateOnly BillingMonth { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public long GenerationWh { get; set; }
    public long SurplusWh { get; set; }
}

/// <summary>The run's copy of one half-hour's generation and its surplus. Writer: the settlement command.</summary>
public sealed class SettlementInterval
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid SettlementRunId { get; set; }
    public DateTime IntervalStartUtc { get; set; }
    public long GenerationWh { get; set; }
    public long SurplusWh { get; set; }
}

/// <summary>One site's share of one half-hour. Writer: the settlement command.</summary>
public sealed class Allocation
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid SettlementRunId { get; set; }
    public Guid SiteId { get; set; }
    public DateTime IntervalStartUtc { get; set; }
    public long ConsumptionWh { get; set; }
    public long PpaWh { get; set; }
    public long TopUpWh { get; set; }
}

/// <summary>One customer's invoice for one month; its status is derived, never stored. Writer: the invoicing command.</summary>
public sealed class Invoice
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid CustomerId { get; set; }
    public Guid SettlementRunId { get; set; }
    public DateOnly BillingMonth { get; set; }
    public required string Number { get; set; }
    public Guid? CorrectsInvoiceId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public decimal TotalYen { get; set; }
}

/// <summary>One site's PPA or top-up line on an invoice. Writer: the invoicing command, with its invoice.</summary>
public sealed class InvoiceLine
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid InvoiceId { get; set; }
    public Guid SiteId { get; set; }
    public LineKind Kind { get; set; }
    public required string Description { get; set; }
    public long EnergyWh { get; set; }
    public decimal UnitPriceYenPerKwh { get; set; }
    public int TaxRatePercent { get; set; }
    public decimal AmountYen { get; set; }
}

/// <summary>An invoice's tax at one rate. Writer: the invoicing command, with its invoice.</summary>
public sealed class InvoiceTaxLine
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid InvoiceId { get; set; }
    public int TaxRatePercent { get; set; }
    public decimal TaxableAmountYen { get; set; }
    public decimal TaxYen { get; set; }
}

/// <summary>The approval that issues an invoice; never updated or deleted. Writer: the approval command.</summary>
public sealed class Approval
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid InvoiceId { get; set; }
    public required string ApprovedBy { get; set; }
    public DateTime ApprovedAtUtc { get; set; }
}
