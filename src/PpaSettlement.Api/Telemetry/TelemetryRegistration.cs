using Azure.Monitor.OpenTelemetry.AspNetCore;
using OpenTelemetry.Instrumentation.AspNetCore;
using OpenTelemetry.Logs;
using PpaSettlement.Api.Health;

namespace PpaSettlement.Api.Telemetry;

/// <summary>
/// The API's traces, metrics and logs, sent to Application Insights through OpenTelemetry (the Azure Monitor
/// distribution) when the platform gives the app a connection string, and sent nowhere otherwise: tests and a
/// developer's machine export nothing.
/// </summary>
/// <remarks>
/// What is kept out of the telemetry, whatever a request carries:
/// <list type="bullet">
/// <item>Request bodies: no instrumentation the distribution adds reads one.</item>
/// <item>Query string values: the distribution turns the ASP.NET Core and HttpClient instrumentations' redaction off
/// unless their settings are already present, so they are set here to keep it on (each value becomes
/// <c>Redacted</c>); and ASP.NET Core's own logs below Warning, whose request lines carry the full query string, are
/// not exported.</item>
/// <item>SQL parameter values: the distribution's SqlClient instrumentation reads the command's text only, and with
/// its defaults not even that; EF Core logs a parameter's value only with sensitive data logging, which is off.</item>
/// </list>
/// </remarks>
public static class TelemetryRegistration
{
    /// <summary>The setting App Service gives the app, and the distribution reads.</summary>
    public const string ConnectionStringKey = "APPLICATIONINSIGHTS_CONNECTION_STRING";

    /// <summary>The ASP.NET Core instrumentation's switch: <c>true</c> would record query string values.</summary>
    public const string AspNetCoreQueryRedactionOffKey = "OTEL_DOTNET_EXPERIMENTAL_ASPNETCORE_DISABLE_URL_QUERY_REDACTION";

    /// <summary>The HttpClient instrumentation's switch: <c>true</c> would record query string values.</summary>
    public const string HttpClientQueryRedactionOffKey = "OTEL_DOTNET_EXPERIMENTAL_HTTPCLIENT_DISABLE_URL_QUERY_REDACTION";

    /// <summary>
    /// Adds the exporter when <see cref="ConnectionStringKey"/> is set, and nothing otherwise. Returns whether it did.
    /// </summary>
    public static bool AddTelemetry(this WebApplicationBuilder builder)
    {
        if (string.IsNullOrWhiteSpace(builder.Configuration[ConnectionStringKey]))
        {
            return false;
        }

        // Added last, so these values win over the environment's: query string values are always redacted.
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [AspNetCoreQueryRedactionOffKey] = "false",
            [HttpClientQueryRedactionOffKey] = "false",
        });

        builder.Services.AddOpenTelemetry().UseAzureMonitor(options =>
        {
            // Live metrics polls its service every few seconds for as long as the process runs, which spends the free
            // plan's daily CPU allowance; nothing here reads it, and the stored telemetry does not need it.
            options.EnableLiveMetrics = false;
            // The performance counters (process CPU, memory, exception rate) are sampled in the background for as
            // long as the process runs, on the same CPU allowance; nothing here reads them either. The standard
            // metrics, derived from the requests and dependencies already traced, stay on.
            options.EnablePerformanceCounters = false;
        });

        // App Service's health check calls /health every minute: those requests are left out of the traces, so they
        // neither fill the workspace nor crowd the requests a reader looks for. Only that path, matched whole, with or
        // without the trailing slash routing also serves it under; a path below it is traced.
        builder.Services.Configure<AspNetCoreTraceInstrumentationOptions>(options =>
            options.Filter = context =>
                !context.Request.Path.Equals(HostHealth.Path, StringComparison.OrdinalIgnoreCase)
                && !context.Request.Path.Equals(HostHealth.Path + "/", StringComparison.OrdinalIgnoreCase));

        // ASP.NET Core's information logs name each request with its full query string.
        builder.Logging.AddFilter<OpenTelemetryLoggerProvider>("Microsoft.AspNetCore", LogLevel.Warning);

        return true;
    }
}
