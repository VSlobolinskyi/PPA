namespace PpaSettlement.Api.Pipeline;

/// <summary>
/// A handler's answer when the record a request names does not exist; the host answers it as 404 problem details.
/// </summary>
public sealed class NotFoundException(string record, object id) : Exception($"No {record} has the id {id}.")
{
    /// <summary>The record's name, as SPEC.md section 2 names it.</summary>
    public string Record { get; } = record;

    /// <summary>The id the request gave.</summary>
    public object Id { get; } = id;
}
