using PpaSettlement.Data.Commands;

namespace PpaSettlement.Tests.Commands;

/// <summary>
/// The reading command's input, through the commands' validation step as the pipeline runs it, with no database: a
/// refused command never reaches its handler.
/// </summary>
[Trait("Kind", "unit")]
public sealed class ReadingCommandValidatorTests
{
    private static readonly Guid Tenant = Guid.Parse("6f1c2a52-0f7e-4d8e-9a43-3b1d7f0c5e21");
    private static readonly Guid Plant = Guid.Parse("0b9e4d1a-7c35-4f62-8e1b-5a2c9d3f7e40");
    private static readonly Guid Site = Guid.Parse("c4a7e2f9-1d36-4b85-a0e3-8f6b2c1d9e57");
    private static readonly DateTime Start = new(2026, 11, 10, 3, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// SPEC.md section 2, the reading command: a command that names one half-hour of one plant or site more than once
    /// is refused as <c>InvalidInput</c>, naming that half-hour, before its handler runs; a plant and a site at the
    /// same half-hour are two half-hours, and pass.
    /// </summary>
    [Fact]
    public async Task HalfHourNamedTwiceRefused()
    {
        var site = await ValidateAsync(new ReadingCommand(Tenant,
            [new(ReadingSource.Site, Site, Start, 1), new(ReadingSource.Site, Site, Start, 2)]));
        AssertNamesTheHalfHour(site, ReadingSource.Site, Site);

        var plant = await ValidateAsync(new ReadingCommand(Tenant,
            [new(ReadingSource.Plant, Plant, Start, 5), new(ReadingSource.Site, Site, Start, 1), new(ReadingSource.Plant, Plant, Start, 5)]));
        AssertNamesTheHalfHour(plant, ReadingSource.Plant, Plant);

        var both = await ValidateAsync(new ReadingCommand(Tenant,
            [new(ReadingSource.Plant, Plant, Start, 5), new(ReadingSource.Site, Site, Start, 1)]));
        Assert.True(both.HandlerRan, both.Result.ToString());
        Assert.Equal(2, both.Result.Value);
    }

    /// <summary>
    /// A copy of a command made with <c>with</c> is a new command with a new write key, so a correction built from an
    /// earlier command writes; the same <c>with</c> can still set the key.
    /// </summary>
    [Fact]
    public async Task CopyDrawsANewWriteKey()
    {
        var command = new ReadingCommand(Tenant, [new(ReadingSource.Site, Site, Start, 1)]);
        var key = Guid.Parse("5d2e8b1f-3a64-4c97-b0d2-7e1f9a3c6b84");

        var copy = command with { Values = [new(ReadingSource.Site, Site, Start, 2)] };
        Assert.NotEqual(Guid.Empty, copy.WriteKey);
        Assert.NotEqual(command.WriteKey, copy.WriteKey);
        var validated = await ValidateAsync(copy);
        Assert.True(validated.HandlerRan, validated.Result.ToString());
        Assert.Equal(key, (command with { WriteKey = key }).WriteKey);
    }

    private static void AssertNamesTheHalfHour((CommandResult<int> Result, bool HandlerRan) validated, ReadingSource source, Guid id)
    {
        Assert.False(validated.HandlerRan);
        Assert.Equal((CommandErrorCode?)CommandErrorCode.InvalidInput, validated.Result.Error?.Code);
        var message = validated.Result.Error!.Message;
        // Ignoring case: FluentValidation's property-name resolver is process-wide, and the API's host, which other
        // tests in this process start, sets it to camel case.
        Assert.Contains(nameof(ReadingCommand.Values), message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains($"half-hour starting 2026-11-10T03:00:00Z of {source} {id}", message, StringComparison.Ordinal);
    }

    private static async Task<(CommandResult<int> Result, bool HandlerRan)> ValidateAsync(ReadingCommand command)
    {
        var behavior = new CommandValidationBehavior<ReadingCommand, CommandResult<int>>([new ReadingCommandValidator()]);
        var ran = false;
        var result = await behavior.Handle(command, _ =>
        {
            ran = true;
            return Task.FromResult<CommandResult<int>>(command.Values.Count);
        }, TestContext.Current.CancellationToken);
        return (result, ran);
    }
}
