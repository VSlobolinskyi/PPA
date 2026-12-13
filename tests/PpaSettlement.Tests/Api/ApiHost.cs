using FluentValidation;
using MediatR;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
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

    public ProbeValidator ProbeValidator { get; } = new();

    public ProbeHandler ProbeHandler { get; } = new();

    /// <summary>Everything the host logs.</summary>
    public LogRecorder Log { get; } = new();

    /// <summary>How many times the host has resolved a <see cref="SettlementDbContext"/>.</summary>
    public int ContextsResolved => Volatile.Read(ref _contextsResolved);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting($"ConnectionStrings:{Program.ConnectionStringName}", UnreachableDatabase);
        builder.ConfigureLogging(logging => logging.AddProvider(Log));
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IValidator<ProbeRequest>>(ProbeValidator);
            services.AddSingleton<IRequestHandler<ProbeRequest, ProbeResponse>>(ProbeHandler);
            services.AddTransient<IValidator<PairRequest>, PairNameValidator>();
            services.AddTransient<IValidator<PairRequest>, PairSiteValidator>();
            services.AddTransient<IRequestHandler<PairRequest, ProbeResponse>, PairHandler>();
            services.AddTransient<IRequestHandler<MalformedQuery, ProbeResponse>, MalformedHandler>();
            services.AddTransient<IRequestHandler<RecordRequest, RecordResponse>, RecordHandler>();
            // The last registration wins: the host's own context, counted as it is made.
            services.AddScoped(provider =>
            {
                Interlocked.Increment(ref _contextsResolved);
                return new SettlementDbContext(provider.GetRequiredService<DbContextOptions<SettlementDbContext>>());
            });
        });
    }
}
