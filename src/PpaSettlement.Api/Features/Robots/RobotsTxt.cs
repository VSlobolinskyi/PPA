using FastEndpoints;

namespace PpaSettlement.Api.Features.Robots;

/// <summary>
/// <c>GET /robots.txt</c>: every compliant crawler is asked to fetch nothing (rule R4), so crawlers spend none of the
/// free database's allowance. Plain text from the host alone: no tenant, no database context, no other service.
/// </summary>
public sealed class RobotsTxtEndpoint : EndpointWithoutRequest
{
    /// <summary>The path crawlers read.</summary>
    public const string Path = "/robots.txt";

    /// <summary>The body: every user agent, every path disallowed.</summary>
    public const string Body = "User-agent: *\nDisallow: /\n";

    /// <summary>The body's media type.</summary>
    public const string ContentType = "text/plain; charset=utf-8";

    public override void Configure()
    {
        Get(Path);
        AllowAnonymous();
    }

    public override Task HandleAsync(CancellationToken ct) =>
        Send.StringAsync(Body, StatusCodes.Status200OK, ContentType, ct);
}
