using PpaSettlement.Core;

namespace PpaSettlement.Data.Entities;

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
