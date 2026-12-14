using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using PpaSettlement.Core.Time;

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
/// <c>Version</c>. Returns the count written.
/// </summary>
[Writer("the reading command")]
public sealed record ReadingCommand(Guid TenantId, IReadOnlyList<ReadingValue> Values) : ISettlementCommand<int>;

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
    }
}

/// <summary>
/// Finds each plant and site the values name under the command's tenant; then fails as not yet built, until the
/// rules that write readings replace it.
/// </summary>
public sealed class ReadingCommandHandler(SettlementDbContext context) : IRequestHandler<ReadingCommand, CommandResult<int>>
{
    public async Task<CommandResult<int>> Handle(ReadingCommand request, CancellationToken cancellationToken)
    {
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

        return new CommandError(CommandErrorCode.NotYetBuilt, "The reading command's rules are not built yet: SPEC.md section 4.");
    }

    private static List<Guid> Named(ReadingCommand request, ReadingSource source) =>
        request.Values.Where(v => v.Source == source).Select(v => v.SourceId).Distinct().ToList();
}
