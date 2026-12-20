namespace PpaSettlement.Data.Entities;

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
