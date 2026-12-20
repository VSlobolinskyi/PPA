namespace PpaSettlement.Api.Infrastructure.Pipeline;

/// <summary>
/// A handler's answer when the record a request names does not exist; the host answers it as 404 problem details.
/// </summary>
public sealed class NotFoundException : Exception
{
    /// <summary>No <paramref name="record"/> has the id <paramref name="id"/>.</summary>
    public NotFoundException(string record, object id)
        : this(record, "id", id)
    {
    }

    /// <summary>No <paramref name="record"/> has <paramref name="value"/> as its <paramref name="field"/>.</summary>
    public NotFoundException(string record, string field, object value)
        : base($"No {record} has the {field} {value}.")
    {
        Record = record;
        Field = field;
        Value = value;
    }

    /// <summary>The record's name, as SPEC.md section 2 names it.</summary>
    public string Record { get; }

    /// <summary>The field the request named the record by: <c>id</c>, or <c>key</c> for a tenant.</summary>
    public string Field { get; }

    /// <summary>The value the request gave.</summary>
    public object Value { get; }
}
