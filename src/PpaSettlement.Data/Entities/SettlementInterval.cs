namespace PpaSettlement.Data.Entities;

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
