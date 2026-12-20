namespace PpaSettlement.Data.Entities;

/// <summary>The approval that issues an invoice; never updated or deleted. Writer: the approval command.</summary>
public sealed class Approval
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid InvoiceId { get; set; }
    public required string ApprovedBy { get; set; }
    public DateTime ApprovedAtUtc { get; set; }
}
