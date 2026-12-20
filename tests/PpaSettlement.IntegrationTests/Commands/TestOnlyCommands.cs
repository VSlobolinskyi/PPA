using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using PpaSettlement.Data;
using PpaSettlement.Data.Commands;
using PpaSettlement.Data.Entities;

namespace PpaSettlement.IntegrationTests.Commands;

// Test-only commands, through the same pipeline as the four (CommandHost). Each writes readings, records whose writer
// is the reading command, and names that writer, so CommandsWriteOnlyTheirRecords runs them too.

/// <summary>Writes a reading, saves it, then fails with a typed error.</summary>
[Writer("the reading command")]
public sealed record WritesThenFails(Guid TenantId) : ISettlementCommand<int>;

/// <summary>Writes a reading, saves it, then throws.</summary>
[Writer("the reading command")]
public sealed record WritesThenThrows(Guid TenantId) : ISettlementCommand<int>;

/// <summary>
/// Writes a reading, saves it, closes the connection under its transaction (which ends the transaction on the server,
/// as a dropped connection does, so a rollback after it fails), then throws <see cref="ConnectionLost"/>.
/// </summary>
[Writer("the reading command")]
public sealed record WritesThenLosesTheConnection(Guid TenantId) : ISettlementCommand<int>;

/// <summary>The exception <see cref="WritesThenLosesTheConnection"/> throws: the cause its caller must see.</summary>
public sealed class ConnectionLost(string message) : Exception(message);

/// <summary>Writes a reading of <paramref name="EnergyWh"/> and succeeds; its validator refuses a negative value.</summary>
[Writer("the reading command")]
public sealed record WritesWhenValid(Guid TenantId, long EnergyWh = 0) : ISettlementCommand<int>;

public sealed class WritesWhenValidValidator : CommandValidator<WritesWhenValid>
{
    public WritesWhenValidValidator() => RuleFor(c => c.EnergyWh).GreaterThanOrEqualTo(0);
}

/// <summary>
/// Writes, in one save, a reading of each of the tenant's sites at each of three half-hours, each at the next version,
/// and last the first plant's reading at <see cref="TestOnlyCommandHandlers.TakenInterval"/>, at version
/// <paramref name="Version"/>: a key another writer may already hold. The sites' rows are ConsumptionReadings, whose
/// table sorts before GenerationReadings, so EF Core puts them first in the save; with at least four rows, it sends
/// them as one batch.
/// </summary>
[Writer("the reading command")]
public sealed record WritesATakenKey(Guid TenantId, int Version = 1) : ISettlementCommand<int>;

public sealed class TestOnlyCommandHandlers(SettlementDbContext context)
    : IRequestHandler<WritesThenFails, CommandResult<int>>,
        IRequestHandler<WritesThenThrows, CommandResult<int>>,
        IRequestHandler<WritesThenLosesTheConnection, CommandResult<int>>,
        IRequestHandler<WritesWhenValid, CommandResult<int>>,
        IRequestHandler<WritesATakenKey, CommandResult<int>>
{
    /// <summary>The message of each test-only failure.</summary>
    public const string Failure = "A test-only failure after a write.";

    /// <summary>The half-hour of the plant's reading <see cref="WritesATakenKey"/> writes.</summary>
    public static readonly DateTime TakenInterval = new(2026, 11, 20, 6, 0, 0, DateTimeKind.Utc);

    public async Task<CommandResult<int>> Handle(WritesThenFails request, CancellationToken cancellationToken)
    {
        await WriteReadingAsync(0, cancellationToken);
        // Any typed error would do; this one is SPEC.md section 2's.
        return new CommandError(CommandErrorCode.MissingReadings, Failure);
    }

    public async Task<CommandResult<int>> Handle(WritesThenThrows request, CancellationToken cancellationToken)
    {
        await WriteReadingAsync(0, cancellationToken);
        throw new InvalidOperationException(Failure);
    }

    public async Task<CommandResult<int>> Handle(WritesThenLosesTheConnection request, CancellationToken cancellationToken)
    {
        await WriteReadingAsync(0, cancellationToken);
        // Closing the connection rolls its pending transaction back on the server; the transaction object left behind
        // refuses a rollback.
        await context.Database.GetDbConnection().CloseAsync();
        throw new ConnectionLost(Failure);
    }

    public async Task<CommandResult<int>> Handle(WritesWhenValid request, CancellationToken cancellationToken)
    {
        await WriteReadingAsync(request.EnergyWh, cancellationToken);
        return 1;
    }

    public async Task<CommandResult<int>> Handle(WritesATakenKey request, CancellationToken cancellationToken)
    {
        var tenant = context.CurrentTenantId!.Value;
        var sites = await context.Sites.OrderBy(s => s.Code).Select(s => s.Id).ToListAsync(cancellationToken);
        var starts = Enumerable.Range(1, 3).Select(i => TakenInterval.AddMinutes(30 * i)).ToList();
        var versions = await context.ConsumptionReadings
            .Where(r => sites.Contains(r.SiteId) && starts.Contains(r.IntervalStartUtc))
            .GroupBy(r => new { r.SiteId, r.IntervalStartUtc })
            .Select(g => new { g.Key.SiteId, g.Key.IntervalStartUtc, Version = g.Max(r => r.Version) })
            .ToDictionaryAsync(v => (v.SiteId, v.IntervalStartUtc), v => v.Version, cancellationToken);
        foreach (var start in starts)
        {
            foreach (var site in sites)
            {
                context.ConsumptionReadings.Add(new ConsumptionReading
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenant,
                    SiteId = site,
                    IntervalStartUtc = start,
                    Version = versions.GetValueOrDefault((site, start)) + 1,
                    EnergyWh = 1,
                });
            }
        }
        var plant = await context.Plants.OrderBy(p => p.Code).Select(p => p.Id).FirstAsync(cancellationToken);
        context.GenerationReadings.Add(new GenerationReading
        {
            Id = Guid.NewGuid(),
            TenantId = tenant,
            PlantId = plant,
            IntervalStartUtc = TakenInterval,
            Version = request.Version,
            EnergyWh = 1,
        });
        await context.SaveChangesAsync(cancellationToken);
        return sites.Count * starts.Count + 1;
    }

    /// <summary>
    /// A reading of the tenant's first plant, at the next version of one half-hour, saved: a row in the table when the
    /// command's transaction commits.
    /// </summary>
    private async Task WriteReadingAsync(long energyWh, CancellationToken cancel)
    {
        var interval = new DateTime(2026, 11, 10, 3, 0, 0, DateTimeKind.Utc);
        var plant = await context.Plants.OrderBy(p => p.Code).Select(p => p.Id).FirstAsync(cancel);
        var version = await context.GenerationReadings
            .Where(r => r.PlantId == plant && r.IntervalStartUtc == interval)
            .MaxAsync(r => (int?)r.Version, cancel) ?? 0;
        context.GenerationReadings.Add(new GenerationReading
        {
            Id = Guid.NewGuid(),
            TenantId = context.CurrentTenantId!.Value,
            PlantId = plant,
            IntervalStartUtc = interval,
            Version = version + 1,
            EnergyWh = energyWh,
        });
        await context.SaveChangesAsync(cancel);
    }
}
