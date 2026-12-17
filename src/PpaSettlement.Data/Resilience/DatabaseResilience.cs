using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace PpaSettlement.Data.Resilience;

/// <summary>
/// How long, and how often, a database operation is tried again while the database wakes. The free-tier database
/// pauses when idle; the first connection after a pause fails with error 40613 ("Database ... is not currently
/// available") and starts the resume, which takes about a minute (Microsoft's figure for a serverless resume; the
/// service's own readings measured one minute). Both policies are here, with their reasons, and nowhere else.
/// </summary>
/// <param name="Budget">The time an operation may take in all, its attempts and the waits between them.</param>
/// <param name="Delays">
/// The wait before each retry, in order; the last one repeats. A retry is made only when its wait and
/// <paramref name="MinimumAttempt"/> still fit in the budget.
/// </param>
/// <param name="MaxRetryCount">A ceiling on the retries, should every attempt fail at once; the budget ends them first.</param>
/// <param name="MinimumAttempt">The least time worth giving an attempt.</param>
public sealed record RetryPolicy(
    TimeSpan Budget, IReadOnlyList<TimeSpan> Delays, int MaxRetryCount, TimeSpan MinimumAttempt)
{
    /// <summary>
    /// The API's data routes: at most 20 seconds in all (SPEC.md rule R4), retrying after 1, 2, then every 4 seconds.
    /// A visitor's request does not wait out the minute: its first attempt starts the resume, the retries answer as
    /// soon as the database does within the 20 seconds, and after them the route answers 503 with
    /// <c>Retry-After: 30</c>, so the caller's next try lands near the end of the minute.
    /// </summary>
    public static RetryPolicy Api { get; } = new(
        Budget: TimeSpan.FromSeconds(20),
        Delays: [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4)],
        MaxRetryCount: 10,
        MinimumAttempt: TimeSpan.FromSeconds(1));

    /// <summary>
    /// The seed job, which runs once in a deployment and has nobody to answer: about 2 minutes in all, twice the
    /// wake-up's minute, retrying after 2, 5, 10, then every 15 seconds, so it waits the resume out.
    /// </summary>
    public static RetryPolicy Seed { get; } = new(
        Budget: TimeSpan.FromMinutes(2),
        Delays: [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(15)],
        MaxRetryCount: 20,
        MinimumAttempt: TimeSpan.FromSeconds(5));

    /// <summary>The wait before retry number <paramref name="retry"/>, counted from 0.</summary>
    public TimeSpan DelayBefore(int retry) => Delays[Math.Min(retry, Delays.Count - 1)];
}

/// <summary>
/// The time a request's database work must end by, for the request in all: set by the host as the request starts,
/// read by <see cref="WakeUpRetryingExecutionStrategy"/>, so several operations in one request share one budget. It
/// flows with the request's asynchronous work; work started with the flow suppressed (the API's shared load of the
/// tenants) carries none, and its strategy sets its own budget.
/// </summary>
public static class DatabaseDeadline
{
    private static readonly AsyncLocal<DateTimeOffset?> Ambient = new();

    /// <summary>The current deadline, if one is set.</summary>
    public static DateTimeOffset? Current => Ambient.Value;

    /// <summary>Sets <paramref name="deadline"/> until the returned scope is disposed, keeping an earlier one if sooner.</summary>
    public static IDisposable Begin(DateTimeOffset deadline)
    {
        var earlier = Ambient.Value;
        Ambient.Value = earlier is { } set && set < deadline ? set : deadline;
        return new Scope(earlier);
    }

    private sealed class Scope(DateTimeOffset? earlier) : IDisposable
    {
        public void Dispose() => Ambient.Value = earlier;
    }
}

/// <summary>
/// SQL Server's retrying execution strategy, bounded by a <see cref="RetryPolicy"/>'s budget: the errors it retries
/// are EF Core's transient SQL Server errors, the wake-up's 40613 among them; it waits the policy's delays; and each
/// attempt runs with a cancellation that fires when the budget's time is up, so neither the connect (SqlClient
/// abandons an <c>OpenAsync</c> when its token fires) nor a command outlasts the budget. An attempt cut that way fails
/// as a <see cref="TimeoutException"/>, which is retried while time is left; when none is, the operation fails with
/// <see cref="RetryLimitExceededException"/>, the last failure inside it.
/// <para>
/// A connect that SqlClient's own connect timeout ends first (error -2, 15 seconds by default, less than the API's
/// budget) is the database not answering too, as while it resumes: an attempt whose connection never opened and that
/// fails with that error fails as the same <see cref="TimeoutException"/>, so it is retried and ends as the cut does.
/// EF Core leaves -2 out of its transient errors because a timed-out command "can be thrown even if the operation
/// completed successfully"; a connect that never opened sent nothing, so that reason does not hold for it, and a -2
/// from a command on an open connection keeps EF Core's rule. This holds for the seed job as for the API: a connect
/// timing out while its database wakes is the same condition, and its own budget bounds the retries.
/// </para>
/// </summary>
public sealed class WakeUpRetryingExecutionStrategy(
    ExecutionStrategyDependencies dependencies, RetryPolicy policy, TimeProvider time)
    : SqlServerRetryingExecutionStrategy(dependencies, policy.MaxRetryCount, policy.Delays.Max(), errorNumbersToAdd: null)
{
    /// <summary>SqlClient's error number for a timeout, of a connect or of a command.</summary>
    private const int TimeoutErrorNumber = -2;

    private DateTimeOffset _deadline = DateTimeOffset.MaxValue;

    public override async Task<TResult> ExecuteAsync<TState, TResult>(
        TState state,
        Func<DbContext, TState, CancellationToken, Task<TResult>> operation,
        Func<DbContext, TState, CancellationToken, Task<ExecutionResult<TResult>>>? verifySucceeded,
        CancellationToken cancellationToken = default)
    {
        // An operation inside one this strategy already runs is that operation's part: the outer one retries it.
        if (Current is not null)
        {
            return await base.ExecuteAsync(state, operation, verifySucceeded, cancellationToken);
        }

        return await base.ExecuteAsync(
            state,
            async (context, s, token) =>
            {
                var left = _deadline - time.GetUtcNow();
                using var timer = new CancellationTokenSource(left > TimeSpan.Zero ? left : TimeSpan.Zero, time);
                using var attempt = CancellationTokenSource.CreateLinkedTokenSource(token, timer.Token);
                // Whether the attempt's connection has been open: a timeout before it ever opened is the connect's.
                var connection = context.Database.GetDbConnection();
                var opened = connection.State == ConnectionState.Open;
                StateChangeEventHandler onStateChange = (_, change) => opened |= change.CurrentState == ConnectionState.Open;
                connection.StateChange += onStateChange;
                try
                {
                    return await operation(context, s, attempt.Token);
                }
                catch (Exception e) when (timer.IsCancellationRequested && !token.IsCancellationRequested
                    && IsCancellation(e))
                {
                    // The budget's cancellation ended the attempt: it ran out of the budget's time. After the cut, any
                    // SqlException counts as the cut too, since SqlClient reports a cancelled open or command in more
                    // than one shape (IsCancellation); any other failure goes on as itself.
                    throw new TimeoutException("The database did not answer within the time left of the retry budget.", e);
                }
                catch (Exception e) when (!opened && IsTimeout(e))
                {
                    // SqlClient's own connect timeout ended the attempt before the budget did. EF Core does not retry
                    // -2 because a command that timed out "can be thrown even if the operation completed
                    // successfully" (SqlServerTransientExceptionDetector); this connection never opened, so nothing
                    // was sent, and the database did not answer, as at the budget's cut.
                    throw new TimeoutException("The database did not answer the connect within its timeout.", e);
                }
                finally
                {
                    connection.StateChange -= onStateChange;
                }
            },
            verifySucceeded,
            cancellationToken);
    }

    /// <summary>
    /// Whether <paramref name="exception"/>, once the budget's timer has fired, is the budget's cut: an
    /// <see cref="OperationCanceledException"/> or a <see cref="SqlException"/> anywhere in its chain of inner
    /// exceptions, since EF Core wraps a failed save in a <c>DbUpdateException</c>. Any <see cref="SqlException"/>
    /// counts, not one error number: SqlClient reports a cancelled open or command in more than one shape (a cancelled
    /// command, measured on SqlClient 6.1.7, is a SqlException of client-side errors numbered 0 at class 11, "A severe
    /// error occurred on the current command" and "Operation cancelled by user"; a cancelled open can surface as a
    /// cancellation or as a connection error). Any other exception keeps its own type.
    /// </summary>
    private static bool IsCancellation(Exception exception)
    {
        for (Exception? e = exception; e is not null; e = e.InnerException)
        {
            if (e is OperationCanceledException or SqlException)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Whether <paramref name="exception"/>, or an exception in its chain of inner exceptions, is a
    /// <see cref="SqlException"/> holding SqlClient's timeout, error -2 ("Timeout expired").
    /// </summary>
    private static bool IsTimeout(Exception exception)
    {
        for (Exception? e = exception; e is not null; e = e.InnerException)
        {
            if (e is SqlException sql && sql.Errors.Cast<SqlError>().Any(error => error.Number == TimeoutErrorNumber))
            {
                return true;
            }
        }
        return false;
    }

    protected override void OnFirstExecution()
    {
        base.OnFirstExecution();
        var own = time.GetUtcNow() + policy.Budget;
        _deadline = DatabaseDeadline.Current is { } request && request < own ? request : own;
    }

    protected override TimeSpan? GetNextDelay(Exception lastException)
    {
        var retry = ExceptionsEncountered.Count - 1;
        if (retry >= MaxRetryCount)
        {
            return null;
        }
        var delay = policy.DelayBefore(retry);
        return _deadline - time.GetUtcNow() >= delay + policy.MinimumAttempt ? delay : null;
    }
}

/// <summary>The one way the API and the seed job connect to SQL Server.</summary>
public static class DatabaseResilienceExtensions
{
    /// <summary>
    /// SQL Server on <paramref name="connectionString"/>, retried by <see cref="WakeUpRetryingExecutionStrategy"/>
    /// under <paramref name="policy"/>. SqlClient's own retry of a failed connect is turned off
    /// (<c>ConnectRetryCount=0</c>): for an Azure SQL serverless endpoint it defaults to 5 tries 10 seconds apart,
    /// which alone would outlast the API's budget; the strategy is the one layer that retries. A missing connection
    /// string is passed on as it is, so a host that never opens the database needs none.
    /// </summary>
    public static DbContextOptionsBuilder UseSettlementSqlServer(
        this DbContextOptionsBuilder options, string? connectionString, RetryPolicy policy, TimeProvider time)
    {
        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            connectionString = new SqlConnectionStringBuilder(connectionString) { ConnectRetryCount = 0 }.ConnectionString;
        }
        return options.UseSqlServer(connectionString, sql =>
            sql.ExecutionStrategy(dependencies => new WakeUpRetryingExecutionStrategy(dependencies, policy, time)));
    }

    /// <inheritdoc cref="UseSettlementSqlServer(DbContextOptionsBuilder, string?, RetryPolicy, TimeProvider)"/>
    public static DbContextOptionsBuilder<TContext> UseSettlementSqlServer<TContext>(
        this DbContextOptionsBuilder<TContext> options, string? connectionString, RetryPolicy policy, TimeProvider time)
        where TContext : DbContext
    {
        ((DbContextOptionsBuilder)options).UseSettlementSqlServer(connectionString, policy, time);
        return options;
    }
}
