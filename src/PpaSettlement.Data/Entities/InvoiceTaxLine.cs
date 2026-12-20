namespace PpaSettlement.Data.Entities;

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
