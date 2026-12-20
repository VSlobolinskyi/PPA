using System.Data.Common;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using PpaSettlement.Api.Infrastructure.Telemetry;
using PpaSettlement.Data;

namespace PpaSettlement.IntegrationTests.Fixtures;

/// <summary>
/// Counts what the host's database contexts do on the database: each connection opened and each command sent. Added
/// to every context the host makes, the tenants' own included, so a zero means the host did not touch the database.
/// </summary>
public sealed class DatabaseActivity : IDbConnectionInterceptor, IDbCommandInterceptor
{
    private int _connectionsOpened;
    private int _commandsSent;

    /// <summary>How many connections the host's contexts have opened.</summary>
    public int ConnectionsOpened => Volatile.Read(ref _connectionsOpened);

    /// <summary>How many commands the host's contexts have sent.</summary>
    public int CommandsSent => Volatile.Read(ref _commandsSent);

    /// <summary>
    /// The API on <paramref name="database"/>, with no telemetry and this counter on every context it makes;
    /// <paramref name="configure"/> may add to its services.
    /// </summary>
    public WebApplicationFactory<Program> Host(
        WebApplicationFactory<Program> factory, TestDatabase database, Action<IServiceCollection>? configure = null) =>
        factory.WithWebHostBuilder(builder => builder
            .UseSetting($"ConnectionStrings:{Program.ConnectionStringName}", database.ConnectionString)
            .UseSetting(TelemetryRegistration.ConnectionStringKey, "")
            .ConfigureTestServices(services =>
            {
                services.ConfigureDbContext<SettlementDbContext>(options => options.AddInterceptors(this));
                configure?.Invoke(services);
            }));

    public InterceptionResult ConnectionOpening(
        DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
    {
        Interlocked.Increment(ref _connectionsOpened);
        return result;
    }

    public ValueTask<InterceptionResult> ConnectionOpeningAsync(
        DbConnection connection, ConnectionEventData eventData, InterceptionResult result,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _connectionsOpened);
        return ValueTask.FromResult(result);
    }

    public DbCommand CommandInitialized(CommandEndEventData eventData, DbCommand result)
    {
        Interlocked.Increment(ref _commandsSent);
        return result;
    }
}
