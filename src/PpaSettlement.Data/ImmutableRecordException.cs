namespace PpaSettlement.Data;

/// <summary>
/// A save that would update or delete a record the rules say never changes (SPEC.md rules I4 and I6, and section 2's
/// <c>Approval</c>), refused by <see cref="SettlementDbContext"/> before anything is sent. The message names the record
/// and the rule, and no id or value.
/// </summary>
public sealed class ImmutableRecordException(string record, string rule)
    : InvalidOperationException($"The save updates or deletes {record} rows that never change ({rule}); nothing was saved.")
{
    /// <summary>The record refused, the entity's name.</summary>
    public string Record { get; } = record;

    /// <summary>The rule that refuses it.</summary>
    public string Rule { get; } = rule;
}
