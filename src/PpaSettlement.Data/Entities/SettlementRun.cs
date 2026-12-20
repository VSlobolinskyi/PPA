namespace PpaSettlement.Data.Entities;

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
