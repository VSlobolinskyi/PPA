namespace PpaSettlement.Data.Entities;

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
