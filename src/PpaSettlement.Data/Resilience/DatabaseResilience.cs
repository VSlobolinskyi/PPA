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
/// <param name="ConnectCap">
/// The most one attempt's connect may take, in whole seconds, as SqlClient's connect timeout counts them: a connect the
/// database holds without answering ends at it, so a later attempt connects afresh while the budget lasts. An attempt
/// with less of the budget left than the cap is cut at the budget instead.
/// </param>
/// <param name="Delays">
/// The wait before each retry, in order; the last one repeats. A retry is made only when its wait and
/// <paramref name="MinimumAttempt"/> still fit in the budget.
/// </param>
/// <param name="MaxRetryCount">A ceiling on the retries, should every attempt fail at once; the budget ends them first.</param>
/// <param name="MinimumAttempt">The least time worth giving an attempt.</param>
public sealed record RetryPolicy(
    TimeSpan Budget, TimeSpan ConnectCap, IReadOnlyList<TimeSpan> Delays, int MaxRetryCount, TimeSpan MinimumAttempt)
{
    /// <summary>
    /// The API's data routes: at most 20 seconds in all (SPEC.md rule R4), retrying after 1, 2, then every 4 seconds,
    /// each attempt's connect capped at 8 seconds (R4), so a connect the database's gateway holds ends with time left
    /// for a fresh one. A visitor's request does not wait out the minute: its first attempt starts the resume, the
    /// retries answer as soon as the database does within the 20 seconds, and after them the route answers 503 with
    /// <c>Retry-After: 30</c>, so the caller's next try lands near the end of the minute.
    /// </summary>
    public static RetryPolicy Api { get; } = new(
        Budget: TimeSpan.FromSeconds(20),
        ConnectCap: TimeSpan.FromSeconds(8),
        Delays: [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4)],
        MaxRetryCount: 10,
        MinimumAttempt: TimeSpan.FromSeconds(1));

    /// <summary>
    /// The seed job, which runs once in a deployment and has nobody to answer, and the database move's copy job, which
    /// connects to both databases under it: about 2 minutes in all, twice the wake-up's minute, retrying after 2, 5,
    /// 10, then every 15 seconds, so it waits the resume out. Each attempt's connect is capped at 15 seconds,
    /// SqlClient's own default: a held connect ends there, and the 2 minutes hold about five fresh connects (at 0, 17,
    /// 37, 62 and 92 seconds when each is held to the cap), at least one of them after the minute's resume.
    /// </summary>
    public static RetryPolicy Seed { get; } = new(
        Budget: TimeSpan.FromMinutes(2),
        ConnectCap: TimeSpan.FromSeconds(15),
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
/// Each attempt's connect is also capped by the policy's <see cref="RetryPolicy.ConnectCap"/>, below the budget: the
/// connection string <see cref="DatabaseResilienceExtensions"/> builds sets SqlClient's connect timeout to it, so a
/// connect the database holds without answering ends at the cap, or at the budget's cut when less time is left. A
/// sign-in token fetch inside the connect has its own timer of the cap, started when the fetch starts, so a connect
/// whose fetch starts late can run past the cap, up to about twice it; the budget's cut still ends the operation. A
/// connect the cap ends fails with SqlClient's timeout (error -2), which is not among EF Core's transient errors, since
/// a timed-out command "can be thrown even if the operation completed successfully"
/// (<c>SqlServerTransientExceptionDetector</c>). A connect that never opened ran nothing, so the strategy retries it:
/// a -2 that the connection's open raised (<see cref="OpenFailures"/>) fails the attempt as a
/// <see cref="TimeoutException"/>, retried as the budget's cut is. So does a sign-in token fetch the cap cancelled
/// during the open, which SqlClient reports as an error numbered 0, not a -2
/// (<see cref="OpenFailures.IsCancelledTokenFetch"/>). A -2 on an open connection, a command's, keeps EF Core's rule
/// and fails the operation as itself.
/// </para>
/// <para>
/// SqlClient's pool makes one connect at a time, on its own thread, and an abandoned connect keeps running there until
/// the connect timeout ends it: a later open waits behind every connect queued ahead of it, up to the cap for each
/// (measured against a server that never answers, at the API's 8 seconds: four opens on one pool ended at 8, 16, 24
/// and 32 seconds). The budget's cut still ends each operation at its budget, and each such failure is a -2 raised by
/// the open, retried while time is left and the database not answering once none is. Three programs run under this
/// strategy: the API (<see cref="RetryPolicy.Api"/>), and the seed job and the database move's copy job
/// (<see cref="RetryPolicy.Seed"/>).
/// </para>
/// </summary>
public sealed class WakeUpRetryingExecutionStrategy(
    ExecutionStrategyDependencies dependencies, RetryPolicy policy, TimeProvider time)
    : SqlServerRetryingExecutionStrategy(dependencies, policy.MaxRetryCount, policy.Delays.Max(), errorNumbersToAdd: null)
{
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
                catch (Exception e) when (!token.IsCancellationRequested && OpenFailures.IsConnectTimeout(e))
                {
                    // The cap ended a connect, or the sign-in token fetch inside it, before the connection opened:
                    // nothing ran, so the attempt is retried.
                    throw new TimeoutException("The database did not answer the connect within the attempt's cap.", e);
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

/// <summary>The one way the API, the seed job and the database move's copy job connect to SQL Server.</summary>
public static class DatabaseResilienceExtensions
{
    /// <summary>
    /// SQL Server on <paramref name="connectionString"/>, retried by <see cref="WakeUpRetryingExecutionStrategy"/>
    /// under <paramref name="policy"/>, with two of the connection string's settings set by the policy: a value an
    /// operator writes for either in the setting is replaced, so the policy wins.
    /// <list type="bullet">
    /// <item>SqlClient's own retry of a failed connect is turned off (<c>ConnectRetryCount=0</c>): for an Azure SQL
    /// serverless endpoint it defaults to 5 tries 10 seconds apart, which alone would outlast the API's budget; the
    /// strategy is the one layer that retries.</item>
    /// <item>SqlClient's connect timeout (<c>Connect Timeout</c>, whole seconds, 15 by default) is set to
    /// <see cref="ConnectTimeoutSeconds"/>, the policy's cap on one attempt's connect, below the budget: a connect the
    /// database does not answer ends there with SqlClient's error -2, and the strategy retries it, since the connection
    /// never opened (<see cref="OpenFailures"/>), so the operation ends as the database not answering only when the
    /// budget is spent. Without that retry, a timeout shorter than the budget failed the operation with the -2, and
    /// the API answered it 500.</item>
    /// </list>
    /// The pool's blocking period is left at SqlClient's <c>Auto</c>: off for an Azure SQL host, as the deployed one
    /// is; on for any other host, where an open just after a failed connect is handed the stored failure without a new
    /// connect, which the strategy retries in the same way.
    /// A missing connection string is passed on as it is, so a host that never opens the database needs none. The
    /// migrations are read from <see cref="SettlementDbContext.MigrationsAssembly"/>, which only the hosts that apply or
    /// list them ship.
    /// </summary>
    public static DbContextOptionsBuilder UseSettlementSqlServer(
        this DbContextOptionsBuilder options, string? connectionString, RetryPolicy policy, TimeProvider time)
    {
        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            connectionString = new SqlConnectionStringBuilder(connectionString)
            {
                ConnectRetryCount = 0,
                ConnectTimeout = ConnectTimeoutSeconds(policy),
            }.ConnectionString;
        }
        return options
            .UseSqlServer(connectionString, sql => sql
                .MigrationsAssembly(SettlementDbContext.MigrationsAssembly)
                .ExecutionStrategy(dependencies => new WakeUpRetryingExecutionStrategy(dependencies, policy, time)))
            .AddInterceptors(OpenFailures.Marker);
    }

    /// <summary>
    /// The connect timeout, in SqlClient's whole seconds, for <paramref name="policy"/>: its
    /// <see cref="RetryPolicy.ConnectCap"/>. A cap SqlClient cannot hold is refused: one under a second or with a
    /// fraction of one, since the timeout counts whole seconds and reads 0 as no limit at all.
    /// </summary>
    public static int ConnectTimeoutSeconds(RetryPolicy policy)
    {
        var cap = policy.ConnectCap;
        if (cap < TimeSpan.FromSeconds(1) || cap.Ticks % TimeSpan.TicksPerSecond != 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(policy), cap, "A connect cap is a whole number of seconds, at least one.");
        }
        return (int)cap.TotalSeconds;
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
