namespace PpaSettlement.Data.Entities;

/// <summary>A supply point of the customer, covered by the contract. Writer: the seed job.</summary>
public sealed class Site
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid ContractId { get; set; }
    public required string Code { get; set; }
    public required string Name { get; set; }
}
