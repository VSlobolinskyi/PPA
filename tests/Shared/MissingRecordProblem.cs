namespace PpaSettlement.Testing;

/// <summary>
/// The body the API answers for a missing record, a tenant key no tenant has included: RFC 9457 problem details with
/// RFC 9110's 404 type and title. Compiled into both test projects, so both expect the one shape.
/// </summary>
public static class MissingRecordProblem
{
    public const string ContentType = "application/problem+json";

    public const string Type = "https://tools.ietf.org/html/rfc9110#section-15.5.5";

    public const string Title = "Not Found";
}
