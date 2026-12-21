using Microsoft.Net.Http.Headers;

namespace PpaSettlement.Api.Infrastructure.Pipeline;

/// <summary>
/// Rule R6: the data routes (<see cref="DataRoutes"/>) allow a cross-origin read from one origin alone, the page's,
/// read from <see cref="ConfigurationKey"/>. The method allowed is <c>GET</c>, and <c>Retry-After</c> is exposed, so the
/// page reads the wait of a 429 (rule R5) and a 503 (rule R4). With no origin set, or a blank one, the policy names no
/// origin and allows none; a value that is not an origin written <c>https://&lt;host&gt;</c> fails the start. In the
/// Development environment alone, an http loopback origin with a port is accepted too, so the built page can be tested
/// against the API on one machine; in every other environment, Production included, any http origin fails the start.
/// </summary>
/// <remarks>
/// The CORS middleware adds its headers as the response starts, not as the request comes in, so they reach the answers
/// the exception handler rewrites (the 404 of an unknown tenant or record, the 503) as well as the limiter's 429: the
/// handler clears the response's headers, but not what is to be written when it starts. A request with no
/// <c>Origin</c> header is passed on untouched. One origin is allowed, so the middleware adds no <c>Vary: Origin</c>.
/// </remarks>
public static class PageOriginCors
{
    /// <summary>The configuration key that names the page's origin (<c>Cors__PageOrigin</c> as an environment variable).</summary>
    public const string ConfigurationKey = "Cors:PageOrigin";

    /// <summary>The policy's name, which <see cref="DataRoutes"/> applies.</summary>
    public const string PolicyName = "page-origin";

    /// <summary>The policy, for the origin <see cref="ConfigurationKey"/> names, or for none when it names none.</summary>
    public static IServiceCollection AddPageOriginCors(
        this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var origin = PageOrigin(configuration, environment);
        services.AddCors(options => options.AddPolicy(PolicyName, policy =>
        {
            if (origin is not null)
            {
                policy.WithOrigins(origin);
            }
            policy.WithMethods(HttpMethods.Get).WithExposedHeaders(HeaderNames.RetryAfter);
        }));
        return services;
    }

    /// <summary>
    /// The CORS middleware, after routing has matched an endpoint, so it reads the data routes' policy from it, and
    /// before the per-address limit and the tenant's lookup, so their answers carry the headers too.
    /// </summary>
    public static IApplicationBuilder UsePageOriginCors(this IApplicationBuilder app) => app.UseCors();

    /// <summary>
    /// The page's origin from <paramref name="configuration"/>: null when the key is unset or blank, and otherwise
    /// exactly the form <c>https://&lt;host&gt;</c> or <c>https://&lt;host&gt;:&lt;port&gt;</c>, lowercase, with no
    /// path, no trailing slash, no user and no default port, as <see cref="Uri.GetLeftPart"/> writes an origin. When
    /// <paramref name="environment"/> is Development, and only then, <c>http://127.0.0.1:&lt;port&gt;</c>,
    /// <c>http://localhost:&lt;port&gt;</c> and <c>http://[::1]:&lt;port&gt;</c> are accepted too, held to the same
    /// form; the port is required and is not 80, http's default, which a browser leaves out of an origin. Any
    /// other value, a wildcard among them, throws, naming the key and not the value. A value holding <c>@</c> is
    /// refused whole: no origin holds one, and <c>https://@&lt;host&gt;</c> has an empty user that
    /// <see cref="Uri.UserInfo"/> does not show but <see cref="Uri.GetLeftPart"/> writes back.
    /// </summary>
    public static string? PageOrigin(IConfiguration configuration, IHostEnvironment environment)
    {
        var value = configuration[ConfigurationKey];
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || !(uri.Scheme == Uri.UriSchemeHttps || (environment.IsDevelopment() && IsHttpLoopbackWithPort(uri)))
            || value.Contains('@', StringComparison.Ordinal)
            || !string.Equals(value, uri.GetLeftPart(UriPartial.Authority), StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"The setting {ConfigurationKey} must be the page's origin, written https://<host> or " +
                "https://<host>:<port> in lowercase, with no path, no trailing slash, no user and no default port, " +
                "or, in the Development environment alone, a loopback origin of the same form written " +
                "http://<loopback>:<port>, where <loopback> is 127.0.0.1, localhost or [::1]; " +
                "leave it unset to allow no origin.");
        }
        return value;
    }

    /// <summary>Whether <paramref name="uri"/> is http on one of the three loopback hosts, with a port of its own.</summary>
    private static bool IsHttpLoopbackWithPort(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttp && uri.Host is "127.0.0.1" or "localhost" or "[::1]" && !uri.IsDefaultPort;
}
