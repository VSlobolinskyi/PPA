using System.Globalization;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using PpaSettlement.Core.Time;
using PpaSettlement.Data.Entities;

namespace PpaSettlement.Data.Commands;

/// <summary>What a reading is of: the plant's output, or a site's consumption.</summary>
public enum ReadingSource
{
    Plant,
    Site,
}

/// <summary>One half-hour's value: the plant or site, the half-hour's start in UTC (rule H1), and whole Wh.</summary>
public sealed record ReadingValue(ReadingSource Source, Guid SourceId, DateTime IntervalStartUtc, long EnergyWh);

/// <summary>
/// The reading command (SPEC.md section 2): values for many half-hours, each written as a reading at the next
/// <c>Version</c> of its plant or site and half-hour, so a corrected value is a new row and the highest version is the
/// one in force. A command that names one half-hour of one plant or site more than once is refused. Returns the count
/// written.
/// </summary>
[Writer("the reading command")]
public sealed record ReadingCommand(Guid TenantId, IReadOnlyList<ReadingValue> Values) : ISettlementCommand<int>
{
    /// <summary>
    /// A copy made with <c>with</c> is a new command: it copies the tenant and the values and draws a new
    /// <see cref="WriteKey"/> here, because a property initializer of a record with a primary constructor runs only in
    /// the primary constructor.
    /// </summary>
    private ReadingCommand(ReadingCommand original)
    {
        TenantId = original.TenantId;
        Values = original.Values;
        WriteKey = Guid.NewGuid();
    }

    /// <summary>
    /// The key of this command's write, drawn once when the command is built, so every attempt of one send sees the
    /// same key (<see cref="CommandTransactionBehavior{TRequest,TResponse}"/> runs each attempt on the request it was
    /// given). The first value's reading is written with this key as its id, and an attempt that finds that reading
    /// writes nothing: a retry after a commit whose answer was lost, or the same command sent again, writes nothing a
    /// second time. A correction is a new command; a copy made with <c>with</c> is one, since the copy constructor
    /// draws a new key. No caller sets the key: one a caller chose could be another tenant's reading's id, and the
    /// answer would tell that caller the id exists (rule T2).
    /// </summary>
    public Guid WriteKey { get; } = Guid.NewGuid();
}

public sealed class ReadingCommandValidator : CommandValidator<ReadingCommand>
{
    public ReadingCommandValidator()
    {
        RuleFor(c => c.Values).NotEmpty();
        // A null value is refused here; the child rules below are not run on it.
        RuleForEach(c => c.Values).NotNull().ChildRules(value =>
        {
            value.RuleFor(v => v.Source).IsInEnum();
            value.RuleFor(v => v.SourceId).NotEmpty();
            value.RuleFor(v => v.IntervalStartUtc).Must(HalfHour.IsAligned)
                .WithMessage("'{PropertyName}' must be a UTC instant at minute 0 or 30 with no seconds (rule H1).");
            value.RuleFor(v => v.EnergyWh).GreaterThanOrEqualTo(0);
        });
        // Each half-hour of a plant or site is named once: two values for it would be two versions in one command.
        RuleFor(c => c.Values).Custom((values, context) =>
        {
            var repeated = (values ?? []).OfType<ReadingValue>()
                .GroupBy(v => (v.Source, v.SourceId, v.IntervalStartUtc))
                .Where(g => g.Count() > 1)
                .Select(g => g.Key);
            foreach (var (source, id, start) in repeated)
            {
                context.AddFailure(string.Create(CultureInfo.InvariantCulture,
                    $"The half-hour starting {start:yyyy-MM-dd'T'HH:mm:ss'Z'} of {source} {id} is named more than once; a command names each half-hour of a plant or site once."));
            }
        });
    }
}

/// <summary>
/// Writes each value as a reading at the next <c>Version</c> of its plant or site and half-hour, under the command's
/// tenant, after finding each plant and site the values name; an attempt that finds the reading written with the
/// command's <see cref="ReadingCommand.WriteKey"/> writes nothing and answers as the first did.
/// </summary>
public sealed class ReadingCommandHandler(SettlementDbContext context) : IRequestHandler<ReadingCommand, CommandResult<int>>
{
    public async Task<CommandResult<int>> Handle(ReadingCommand request, CancellationToken cancellationToken)
    {
        // Every reading of the command is in the one transaction that writes the first, so finding it means an
        // earlier attempt's commit reached the server.
        if (await WrittenAlreadyAsync(request, cancellationToken))
        {
            return request.Values.Count;
        }

        // The validator has refused an empty id, so Guid.Empty here means every id was found.
        var plantIds = Named(request, ReadingSource.Plant);
        var plants = await context.Plants.Where(p => plantIds.Contains(p.Id)).Select(p => p.Id).ToListAsync(cancellationToken);
        var missingPlant = plantIds.Except(plants).FirstOrDefault();
        if (missingPlant != Guid.Empty)
        {
            return CommandError.NotFound(nameof(Plant), missingPlant);
        }

        var siteIds = Named(request, ReadingSource.Site);
        var sites = await context.Sites.Where(s => siteIds.Contains(s.Id)).Select(s => s.Id).ToListAsync(cancellationToken);
        var missingSite = siteIds.Except(sites).FirstOrDefault();
        if (missingSite != Guid.Empty)
        {
            return CommandError.NotFound(nameof(Site), missingSite);
        }

        var plantVersions = await PlantVersionsAsync(request, plantIds, cancellationToken);
        var siteVersions = await SiteVersionsAsync(request, siteIds, cancellationToken);
        for (var i = 0; i < request.Values.Count; i++)
        {
            var value = request.Values[i];
            var id = i == 0 ? request.WriteKey : Guid.NewGuid();
            var key = (value.SourceId, value.IntervalStartUtc);
            if (value.Source == ReadingSource.Plant)
            {
                context.GenerationReadings.Add(new GenerationReading
                {
                    Id = id,
                    TenantId = request.TenantId,
                    PlantId = value.SourceId,
                    IntervalStartUtc = value.IntervalStartUtc,
                    Version = plantVersions.GetValueOrDefault(key) + 1,
                    EnergyWh = value.EnergyWh,
                });
            }
            else
            {
                context.ConsumptionReadings.Add(new ConsumptionReading
                {
                    Id = id,
                    TenantId = request.TenantId,
                    SiteId = value.SourceId,
                    IntervalStartUtc = value.IntervalStartUtc,
                    Version = siteVersions.GetValueOrDefault(key) + 1,
                    EnergyWh = value.EnergyWh,
                });
            }
        }

        await context.SaveChangesAsync(cancellationToken);
        return request.Values.Count;
    }

    /// <summary>Whether the first value's table holds a reading of the command's tenant whose id is its write key.</summary>
    private async Task<bool> WrittenAlreadyAsync(ReadingCommand request, CancellationToken cancellationToken) =>
        request.Values[0].Source == ReadingSource.Plant
            ? await context.GenerationReadings.AnyAsync(r => r.Id == request.WriteKey, cancellationToken)
            : await context.ConsumptionReadings.AnyAsync(r => r.Id == request.WriteKey, cancellationToken);

    /// <summary>
    /// The highest version of each plant's half-hour in the range the command's plant values span, in one query.
    /// </summary>
    private async Task<Dictionary<(Guid, DateTime), int>> PlantVersionsAsync(
        ReadingCommand request, List<Guid> plantIds, CancellationToken cancellationToken)
    {
        if (plantIds.Count == 0)
        {
            return [];
        }
        var (from, to) = Span(request, ReadingSource.Plant);
        var highest = await context.GenerationReadings
            .Where(r => plantIds.Contains(r.PlantId) && r.IntervalStartUtc >= from && r.IntervalStartUtc <= to)
            .GroupBy(r => new { r.PlantId, r.IntervalStartUtc })
            .Select(g => new { g.Key.PlantId, g.Key.IntervalStartUtc, Version = g.Max(r => r.Version) })
            .ToListAsync(cancellationToken);
        return highest.ToDictionary(h => (h.PlantId, h.IntervalStartUtc), h => h.Version);
    }

    /// <summary>
    /// The highest version of each site's half-hour in the range the command's site values span, in one query.
    /// </summary>
    private async Task<Dictionary<(Guid, DateTime), int>> SiteVersionsAsync(
        ReadingCommand request, List<Guid> siteIds, CancellationToken cancellationToken)
    {
        if (siteIds.Count == 0)
        {
            return [];
        }
        var (from, to) = Span(request, ReadingSource.Site);
        var highest = await context.ConsumptionReadings
            .Where(r => siteIds.Contains(r.SiteId) && r.IntervalStartUtc >= from && r.IntervalStartUtc <= to)
            .GroupBy(r => new { r.SiteId, r.IntervalStartUtc })
            .Select(g => new { g.Key.SiteId, g.Key.IntervalStartUtc, Version = g.Max(r => r.Version) })
            .ToListAsync(cancellationToken);
        return highest.ToDictionary(h => (h.SiteId, h.IntervalStartUtc), h => h.Version);
    }

    private static List<Guid> Named(ReadingCommand request, ReadingSource source) =>
        request.Values.Where(v => v.Source == source).Select(v => v.SourceId).Distinct().ToList();

    private static (DateTime From, DateTime To) Span(ReadingCommand request, ReadingSource source)
    {
        var starts = request.Values.Where(v => v.Source == source).Select(v => v.IntervalStartUtc).ToList();
        return (starts.Min(), starts.Max());
    }
}
