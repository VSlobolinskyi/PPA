using System.Data.Common;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using PpaSettlement.Data;
using PpaSettlement.Data.Commands;
using PpaSettlement.Data.Resilience;

namespace PpaSettlement.IntegrationTests.Commands;

/// <summary>
/// The commands on one test database, registered as <see cref="CommandRegistration.AddSettlementCommands"/> registers
/// them, with this assembly's test-only commands and validators beside the four: the behaviours it registers apply to
/// them too. Each command is sent in a scope of its own, as a caller of the commands sends it. It counts the database
/// transactions the commands start.
/// </summary>
public sealed class CommandHost : IAsyncDisposable
{
    private readonly ServiceProvider _services;
    private readonly TransactionCounter _transactions = new();

    /// <summary>
    /// The commands on <paramref name="database"/>; with <paramref name="retry"/>, on SQL Server as the API and the
    /// seed job configure it, under that retry policy, with <paramref name="interceptors"/> added to every context.
    /// </summary>
    public CommandHost(TestDatabase database, RetryPolicy? retry = null, params IInterceptor[] interceptors)
    {
        var services = new ServiceCollection();
        services.AddDbContext<SettlementDbContext>(options =>
        {
            if (retry is null)
            {
                // No retrying strategy, but the hosts' batch size, so a save sends its rows as the hosts send them.
                options.UseSqlServer(database.ConnectionString,
                    sql => sql.MaxBatchSize(DatabaseResilienceExtensions.WriteBatchSize));
            }
            else
            {
                options.UseSettlementSqlServer(database.ConnectionString, retry, TimeProvider.System);
            }
            options.AddInterceptors([_transactions, .. interceptors]);
        });
        services.AddSettlementCommands();
        services.AddMediatR(config => config.RegisterServicesFromAssemblyContaining<CommandHost>());
        services.AddValidatorsFromAssemblyContaining<CommandHost>();
        _services = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    /// <summary>How many database transactions have started on this host's contexts.</summary>
    public int TransactionsStarted => _transactions.Started;

    /// <summary>The host's scopes, for code that sends the commands itself, one scope each: the seed's chain.</summary>
    public IServiceScopeFactory Scopes => _services.GetRequiredService<IServiceScopeFactory>();

    public async Task<CommandResult<T>> SendAsync<T>(ISettlementCommand<T> command, CancellationToken cancel)
    {
        await using var scope = _services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IMediator>().Send(command, cancel);
    }

    /// <summary>Sends a command whose result type the caller does not know, and gives its result.</summary>
    public async Task<ICommandResult> SendAsync(ISettlementCommand command, CancellationToken cancel)
    {
        await using var scope = _services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<IMediator>().Send(command, cancel);
        return result as ICommandResult
            ?? throw new InvalidOperationException($"{command.GetType().Name} answered no command result");
    }

    /// <summary>Runs <paramref name="work"/> in one scope, with that scope's context and mediator.</summary>
    public async Task InScopeAsync(Func<SettlementDbContext, IMediator, Task> work)
    {
        await using var scope = _services.CreateAsyncScope();
        await work(scope.ServiceProvider.GetRequiredService<SettlementDbContext>(),
            scope.ServiceProvider.GetRequiredService<IMediator>());
    }

    public ValueTask DisposeAsync() => _services.DisposeAsync();

    private sealed class TransactionCounter : DbTransactionInterceptor
    {
        private int _started;

        public int Started => Volatile.Read(ref _started);

        public override ValueTask<DbTransaction> TransactionStartedAsync(
            DbConnection connection, TransactionEndEventData eventData, DbTransaction result,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _started);
            return base.TransactionStartedAsync(connection, eventData, result, cancellationToken);
        }

        public override DbTransaction TransactionStarted(
            DbConnection connection, TransactionEndEventData eventData, DbTransaction result)
        {
            Interlocked.Increment(ref _started);
            return base.TransactionStarted(connection, eventData, result);
        }
    }
}
