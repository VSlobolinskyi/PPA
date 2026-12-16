using Microsoft.EntityFrameworkCore;

namespace PpaSettlement.Data.Resilience;

/// <summary>
/// Work that starts its own transaction, run as one unit inside the context's execution strategy: under a retrying
/// strategy, EF Core refuses a user-started transaction outside it, and a transient failure (the database waking) rolls
/// the attempt back and runs the whole unit again from its start. Each attempt after the first starts with nothing
/// tracked, so a failed attempt's rows are never saved by the next. An attempt whose commit reached the server
/// although its answer was lost is run again too: the unit must tolerate that (the seed's empty-database check does),
/// or its callers must accept it.
/// </summary>
public static class RetriableUnit
{
    /// <summary>Runs <paramref name="attempt"/> as one unit, as often as the context's execution strategy allows.</summary>
    public static Task<TResult> RunAsync<TResult>(
        DbContext context, Func<CancellationToken, Task<TResult>> attempt, CancellationToken cancellationToken)
    {
        var attempts = 0;
        return context.Database.CreateExecutionStrategy().ExecuteAsync(
            ct =>
            {
                if (attempts++ > 0)
                {
                    context.ChangeTracker.Clear();
                }
                return attempt(ct);
            },
            cancellationToken);
    }
}
