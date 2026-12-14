using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PpaSettlement.Data;
using PpaSettlement.Data.Commands;

namespace PpaSettlement.IntegrationTests.Commands;

/// <summary>
/// The commands on one test database, registered as <see cref="CommandRegistration.AddSettlementCommands"/> registers
/// them, with this assembly's test-only commands beside the four. Each command is sent in a scope of its own, as a
/// caller of the commands sends it.
/// </summary>
public sealed class CommandHost : IAsyncDisposable
{
    private readonly ServiceProvider _services;

    public CommandHost(TestDatabase database)
    {
        var services = new ServiceCollection();
        services.AddDbContext<SettlementDbContext>(options => options.UseSqlServer(database.ConnectionString));
        services.AddSettlementCommands(typeof(CommandHost).Assembly);
        _services = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    public async Task<CommandResult<T>> SendAsync<T>(ICommand<T> command, CancellationToken cancel)
    {
        await using var scope = _services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IMediator>().Send(command, cancel);
    }

    /// <summary>Sends a command whose result type the caller does not know, and gives its result.</summary>
    public async Task<ICommandResult> SendAsync(ICommand command, CancellationToken cancel)
    {
        await using var scope = _services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<IMediator>().Send(command, cancel);
        return result as ICommandResult
            ?? throw new InvalidOperationException($"{command.GetType().Name} answered no command result");
    }

    public ValueTask DisposeAsync() => _services.DisposeAsync();
}
