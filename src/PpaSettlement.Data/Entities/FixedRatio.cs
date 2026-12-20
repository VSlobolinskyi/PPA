namespace PpaSettlement.Data.Entities;

/// <summary>A site's fixed share of the plant's output for one billing month. Writer: the seed job.</summary>
public sealed class FixedRatio
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid SiteId { get; set; }
    public DateOnly BillingMonth { get; set; }
    public decimal Ratio { get; set; }
}
