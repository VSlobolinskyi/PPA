using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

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

    /// <summary>
    /// Checks that <paramref name="response"/> is a missing record's 404: the status, the content type, the type and
    /// title above, and exactly <paramref name="detail"/>. Gives the body as answered.
    /// </summary>
    public static async Task<string> AssertAsync(HttpResponseMessage response, string detail, CancellationToken cancel)
    {
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(ContentType, response.Content.Headers.ContentType?.MediaType);
        var text = await response.Content.ReadAsStringAsync(cancel);
        using var body = JsonDocument.Parse(text);
        Assert.Equal(404, body.RootElement.GetProperty("status").GetInt32());
        Assert.Equal(Type, body.RootElement.GetProperty("type").GetString());
        Assert.Equal(Title, body.RootElement.GetProperty("title").GetString());
        Assert.Equal(detail, body.RootElement.GetProperty("detail").GetString());
        return text;
    }

    /// <summary>
    /// A missing record's body with the two parts that differ from request to request taken out: the
    /// <c>traceId</c>'s value emptied, and each occurrence of the requested <paramref name="value"/> replaced by
    /// <c>{value}</c>. Two such bodies are equal only when every other byte is.
    /// </summary>
    public static string Comparable(string body, string value) =>
        Regex.Replace(body, "\"traceId\":\"[^\"]*\"", "\"traceId\":\"\"").Replace(value, "{value}", StringComparison.Ordinal);
}
