using System.Globalization;
using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using IPNetwork = System.Net.IPNetwork;

namespace PpaSettlement.Api.Infrastructure.Pipeline;

/// <summary>
/// Rule R5: each client address may send the data routes (<see cref="DataRoutes"/>) at most <see cref="PermitLimit"/>
/// requests in each fixed window of <see cref="WindowSeconds"/> seconds, with no queue; past that, until the window
/// ends, a data route answers 429 with a problem-details body and <c>Retry-After</c>, before the tenant's key is looked
/// up or anything reads the database. The counts live in this process's memory.
/// </summary>
/// <remarks>
/// <para>
/// The client address. App Service's front ends terminate TLS and pass the request on; a peer in the private ranges
/// <c>10.0.0.0/8</c>, <c>172.16.0.0/12</c> and <c>192.168.0.0/16</c> is taken to be one of them. From such a peer,
/// ASP.NET Core's forwarded headers middleware replaces the connection's address with the rightmost
/// <c>X-Forwarded-For</c> entry, its port dropped (<c>ForwardLimit</c> 1, so no entry to its left, which a client can
/// write, is ever read). The ranges are trusted in both forms a connection's address arrives in, IPv4 and IPv4-mapped
/// IPv6. ASP.NET Core trusts loopback by default (<c>KnownProxies</c> holds <c>::1</c>, <c>KnownIPNetworks</c>
/// <c>127.0.0.0/8</c>); both lists are cleared before the ranges are added, so a peer outside them, loopback
/// included, is counted under its own address.
/// </para>
/// <para>
/// Two cases the middleware alone answers otherwise than R5, noted by <see cref="UseClientAddress"/> before it runs:
/// <list type="bullet">
/// <item>A connection with no address. The middleware takes the rightmost entry then, from any sender: "For the first
/// instance, allow remoteIp to be null for servers that don't support it natively" (ASP.NET Core
/// <c>ForwardedHeadersMiddleware.cs</c> on <c>release/10.0</c>, lines 223-224, where the trust check runs only
/// <c>if (currentValues.RemoteIpAndPort != null &amp;&amp; checkKnownIps ...)</c>). R5 counts every request with no
/// address in one shared count, whatever its header says.</item>
/// <item>An empty rightmost entry (<c>X-Forwarded-For: 203.0.113.7, </c>). The middleware reads the header through
/// <c>GetCommaSeparatedValues</c> (line 132), which leaves empty entries out, so the entry to its left would become
/// the rightmost. R5 counts a request whose rightmost entry is missing under the connection's own address.</item>
/// </list>
/// </para>
/// <para>
/// A refused request takes no permit and does not move the window. A partition's window starts when its limiter is
/// made, at the address's first request; a limiter whose permits are all back and that has been idle for more than
/// 10 seconds is dropped, so the next request from that address starts a new window.
/// </para>
/// </remarks>
public static class ClientAddressLimit
{
    /// <summary>The policy's name, which <see cref="DataRoutes"/> applies.</summary>
    public const string PolicyName = "client-address";

    /// <summary>The requests one address may send the data routes in one window.</summary>
    public const int PermitLimit = 30;

    /// <summary>The window's length, in seconds; also <c>Retry-After</c>, the most a refused caller waits.</summary>
    public const int WindowSeconds = 60;

    /// <summary>The value of a refusal's <c>Retry-After</c>: the window's length, whatever the lease reports.</summary>
    public static readonly string RetryAfterSeconds = WindowSeconds.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// The partition every request with no address shares: not an address, so no real address is ever counted in it.
    /// </summary>
    public const string NoAddressPartition = "no-address";

    /// <summary>The refusal body's title.</summary>
    public const string Title = "Too many requests";

    /// <summary>The refusal body's detail.</summary>
    public static readonly string Detail =
        $"This address has sent the data routes more than {PermitLimit} requests in {WindowSeconds} seconds; " +
        $"try again in {WindowSeconds} seconds.";

    /// <summary>App Service's front ends' networks, as its page for ASP.NET Core apps gives them, in both forms.</summary>
    public static IReadOnlyList<IPNetwork> FrontEndNetworks { get; } =
    [
        IPNetwork.Parse("10.0.0.0/8"),
        IPNetwork.Parse("172.16.0.0/12"),
        IPNetwork.Parse("192.168.0.0/16"),
        IPNetwork.Parse("::ffff:10.0.0.0/104"),
        IPNetwork.Parse("::ffff:172.16.0.0/108"),
        IPNetwork.Parse("::ffff:192.168.0.0/112"),
    ];

    /// <summary>The forwarded headers' settings and the limiter's policy.</summary>
    public static IServiceCollection AddClientAddressLimit(this IServiceCollection services)
    {
        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor;
            options.ForwardLimit = 1;
            options.KnownProxies.Clear();
            options.KnownIPNetworks.Clear();
            foreach (var network in FrontEndNetworks)
            {
                options.KnownIPNetworks.Add(network);
            }
        });

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = (rejected, cancellationToken) =>
            {
                rejected.HttpContext.Response.Headers.RetryAfter = RetryAfterSeconds;
                return new ValueTask(TypedResults
                    .Problem(statusCode: StatusCodes.Status429TooManyRequests, title: Title, detail: Detail)
                    .ExecuteAsync(rejected.HttpContext));
            };
            options.AddPolicy(PolicyName, context => RateLimitPartition.GetFixedWindowLimiter(
                PartitionKey(context),
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = PermitLimit,
                    Window = TimeSpan.FromSeconds(WindowSeconds),
                    QueueLimit = 0,
                    AutoReplenishment = true,
                }));
        });
        return services;
    }

    /// <summary>
    /// Notes what the connection said before the forwarded headers middleware runs (its address, and whether the
    /// header's rightmost entry is empty), then runs that middleware. Before routing, so every later step sees the
    /// client's address.
    /// </summary>
    public static IApplicationBuilder UseClientAddress(this IApplicationBuilder app)
    {
        app.Use((context, next) =>
        {
            var forwardedFor = context.Request.Headers[ForwardedHeadersDefaults.XForwardedForHeaderName];
            context.Features.Set(new ClientAddressNote(
                context.Connection.RemoteIpAddress,
                forwardedFor.Count > 0 && IsEmptyRightmost(forwardedFor[^1])));
            return next(context);
        });
        return app.UseForwardedHeaders();
    }

    /// <summary>The limiter, after routing has matched an endpoint and before the tenant is resolved.</summary>
    public static IApplicationBuilder UseClientAddressLimit(this IApplicationBuilder app) => app.UseRateLimiter();

    /// <summary>
    /// The count a request falls in: <see cref="NoAddressPartition"/> when its connection had no address; the
    /// connection's own address when the rightmost entry was empty; otherwise the address the forwarded headers
    /// middleware left, an IPv4-mapped one written as IPv4, so one client has one count in either form.
    /// </summary>
    public static string PartitionKey(HttpContext context)
    {
        var note = context.Features.Get<ClientAddressNote>();
        var address = note switch
        {
            null => context.Connection.RemoteIpAddress,
            { Connection: null } => null,
            { RightmostEmpty: true } => note.Connection,
            _ => context.Connection.RemoteIpAddress,
        };
        if (address is null)
        {
            return NoAddressPartition;
        }
        return (address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address).ToString();
    }

    /// <summary>Whether the header's last line ends in an empty entry: nothing, or only spaces, after its last comma.</summary>
    private static bool IsEmptyRightmost(string? lastLine)
    {
        if (lastLine is null)
        {
            return true;
        }
        var comma = lastLine.LastIndexOf(',');
        return string.IsNullOrWhiteSpace(comma < 0 ? lastLine : lastLine[(comma + 1)..]);
    }

    /// <summary>What the connection said before the forwarded headers middleware ran.</summary>
    private sealed record ClientAddressNote(IPAddress? Connection, bool RightmostEmpty);
}
