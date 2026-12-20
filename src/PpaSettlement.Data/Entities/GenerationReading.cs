namespace PpaSettlement.Data.Entities;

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
