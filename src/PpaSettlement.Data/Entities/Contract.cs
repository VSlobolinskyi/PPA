using PpaSettlement.Core;

namespace PpaSettlement.Data.Entities;

/// <summary>One per customer: one plant, the customer's sites, the prices and the allocation. Writer: the seed job.</summary>
public sealed class Contract
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid CustomerId { get; set; }
    public Guid PlantId { get; set; }
    public decimal PpaUnitPriceYenPerKwh { get; set; }
    public decimal TopUpUnitPriceYenPerKwh { get; set; }
    public int TaxRatePercent { get; set; }
    public RemainderMode RemainderMode { get; set; }
    public Guid? RemainderSiteId { get; set; }
}
