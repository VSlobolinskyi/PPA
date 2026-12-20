using FluentValidation;
using MediatR;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PpaSettlement.Api.Infrastructure.Telemetry;
using PpaSettlement.Api.Infrastructure.Vault;
using PpaSettlement.Data;

namespace PpaSettlement.Tests.Api;

/// <summary>
/// The API in memory, with its database named on a host under the reserved <c>.invalid</c> domain, so nothing it does
/// can reach a database. It adds the test-only routes' handlers and validator, and counts each database context the
/// host resolves.
/// </summary>
public sealed class ApiHost : WebApplicationFactory<Program>
{
    public const string UnreachableDatabase = "Server=database.invalid;Database=PpaSettlement;Connect Timeout=5";

    private int _contextsResolved;

    /// <summary>
    /// The probe's validator, one per host, made by the host's container when first resolved. A validator takes its
    /// fields' names as it is built, by FluentValidation's process-wide naming, which the host sets when it starts:
    /// one built before the host starts would name its fields as no running host does. So every test-only validator
    /// is built by the container, as the API's own are, never by the test.
    /// </summary>
    public ProbeValidator ProbeValidator => Services.GetRequiredService<ProbeValidator>();

    /// <summary>The probe's handler, one per host, made by the host's container.</summary>
    public ProbeHandler ProbeHandler => Services.GetRequiredService<ProbeHandler>();

    /// <summary>Everything the host logs.</summary>
    public LogRecorder Log { get; } = new();

    /// <summary>How many times the host has resolved a <see cref="SettlementDbContext"/>.</summary>
    public int ContextsResolved => Volatile.Read(ref _contextsResolved);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting($"ConnectionStrings:{Program.ConnectionStringName}", UnreachableDatabase);
        // No telemetry, whatever the shell's environment holds; a test that wants it sets it again, later.
        builder.UseSetting(TelemetryRegistration.ConnectionStringKey, "");
        // No vault value, whatever the shell's environment holds; a test that wants one sets it again, later.
        builder.UseSetting(VaultValueCheck.Key, "");
        builder.ConfigureLogging(logging => logging.AddProvider(Log));
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<ProbeValidator>();
            services.AddSingleton<IValidator<ProbeRequest>>(provider => provider.GetRequiredService<ProbeValidator>());
            services.AddSingleton<ProbeHandler>();
            services.AddSingleton<IRequestHandler<ProbeRequest, ProbeResponse>>(provider => provider.GetRequiredService<ProbeHandler>());
            services.AddTransient<IValidator<PairRequest>, PairNameValidator>();
            services.AddTransient<IValidator<PairRequest>, PairSiteValidator>();
            services.AddTransient<IRequestHandler<PairRequest, ProbeResponse>, PairHandler>();
            services.AddTransient<IRequestHandler<MalformedQuery, ProbeResponse>, MalformedHandler>();
            services.AddTransient<IRequestHandler<RecordRequest, RecordResponse>, RecordHandler>();
            services.AddTransient<IRequestHandler<LookupRequest, ProbeResponse>, LookupHandler>();
            // The last registration wins: the host's own context, counted as it is made.
            services.AddScoped(provider =>
            {
                Interlocked.Increment(ref _contextsResolved);
                return new SettlementDbContext(provider.GetRequiredService<DbContextOptions<SettlementDbContext>>());
            });
        });
    }
}
