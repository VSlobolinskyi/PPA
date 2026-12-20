using Azure.Monitor.OpenTelemetry.AspNetCore;
using OpenTelemetry.Instrumentation.AspNetCore;
using OpenTelemetry.Logs;
using PpaSettlement.Api.Features.Health;

namespace PpaSettlement.Api.Infrastructure.Telemetry;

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

    /// <summary>
    /// EF Core's categories whose lines, while a request meets a database error, carry the error's exception, and the
    /// least level of each that is still exported. <c>Microsoft.EntityFrameworkCore.Infrastructure</c> below Warning
    /// holds the retry line (<c>ExecutionStrategyRetrying</c>, Information, with the exception that is retried);
    /// <c>Microsoft.EntityFrameworkCore.Query</c> below Critical holds the failed query's line
    /// (<c>QueryIterationFailed</c>, Error, with its exception). Telemetry no longer gets those lines, nor EF Core's other
    /// lines of the two categories below those levels. What it still gets of such a failure is the API's own two
    /// warnings, which name the cause's type and the SQL error's number, never its message: the tenants' load's
    /// ("The tenants' load failed (..., SQL error ...)") and the 503's ("The database did not answer within the retry
    /// budget ... (..., SQL error ...)"); and EF Core's connection line (<c>Database.Connection</c>, Error), which names
    /// the configured server and database, as every SQL dependency span already does, and not the exception.
    /// </summary>
    public static IReadOnlyList<(string Category, LogLevel Level)> EfCoreCategoriesNotExported { get; } =
    [
        ("Microsoft.EntityFrameworkCore.Infrastructure", LogLevel.Warning),
        ("Microsoft.EntityFrameworkCore.Query", LogLevel.Critical),
    ];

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

        // EF Core's two lines that carry a database error's exception, whose message names the server and the database
        // (the paused database's 40613 does): the retry line (Infrastructure, Information) and the failed query's
        // (Query, Error). For this provider only; every other provider keeps them.
        foreach (var (category, level) in EfCoreCategoriesNotExported)
        {
            builder.Logging.AddFilter<OpenTelemetryLoggerProvider>(category, level);
        }

        return true;
    }
}
