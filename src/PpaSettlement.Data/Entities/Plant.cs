namespace PpaSettlement.Data.Entities;

/// <summary>The generating plant whose output the contract sells. Writer: the seed job.</summary>
public sealed class Plant
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public required string Code { get; set; }
}
