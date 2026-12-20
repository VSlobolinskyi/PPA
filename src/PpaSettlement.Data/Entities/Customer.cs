namespace PpaSettlement.Data.Entities;

/// <summary>The corporate buyer. Writer: the seed job.</summary>
public sealed class Customer
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public required string Code { get; set; }
    public required string Name { get; set; }
}
