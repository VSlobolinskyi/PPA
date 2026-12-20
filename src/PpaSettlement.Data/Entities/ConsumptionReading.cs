namespace PpaSettlement.Data.Entities;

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
