namespace PpaSettlement.Data.Entities;

// The records of SPEC.md section 2, one per file under Entities/, in the section's order, with its property names
// and C# types. Every record has Id, and every record but Tenant carries TenantId (rule T1). The column precision,
// the unique keys and the foreign keys are set in SettlementDbContext. The model conformance test
// SpecRecordsMatchModel compares these with the section.

/// <summary>A retailer using the service. Writer: the seed job.</summary>
public sealed class Tenant
{
    public Guid Id { get; set; }
    public required string Key { get; set; }
    public required string LegalName { get; set; }
    public required string RegistrationNumber { get; set; }
}
