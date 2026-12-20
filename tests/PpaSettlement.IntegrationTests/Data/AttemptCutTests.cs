using System.Diagnostics;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using PpaSettlement.Data;
using PpaSettlement.Data.Entities;
using PpaSettlement.Data.Resilience;
using PpaSettlement.IntegrationTests.Fixtures;

namespace PpaSettlement.IntegrationTests.Data;

/// <summary>
/// A try cut at the end of its budget, on SQL Server: SqlClient's answer to a command cancelled by its token is what
/// the strategy turns into a timeout it can retry or give up on.
/// </summary>
[Trait("Kind", "integration")]
[Collection(SqlServerCollection.Name)]
public sealed class AttemptCutTests(SqlServerFixture sql)
{
    /// <summary>
    /// A command that would run ten seconds, under a two-second budget: the strategy cancels it when the budget's time
    /// is up, and the operation fails as retries run out, the last failure a <see cref="TimeoutException"/> whose
    /// cause is SqlClient's cancelled command, within a few seconds rather than ten.
    /// </summary>
    [Fact]
    public async Task CommandCancelledAtTheBudgetIsATimeout()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.MigratedAsync(sql, "attempt_cut", cancel);
        var policy = new RetryPolicy(
            Budget: TimeSpan.FromSeconds(2),
            ConnectCap: TimeSpan.FromSeconds(8),
            Delays: [TimeSpan.FromMilliseconds(100)],
            MaxRetryCount: 10,
            MinimumAttempt: TimeSpan.FromMilliseconds(500));
        await using var context = new SettlementDbContext(new DbContextOptionsBuilder<SettlementDbContext>()
            .UseSettlementSqlServer(database.ConnectionString, policy, TimeProvider.System).Options);

        // Raw SQL runs outside the execution strategy unless it is run inside it, as the seed's lock is.
        var started = Stopwatch.StartNew();
        var failed = await Assert.ThrowsAsync<RetryLimitExceededException>(
            () => context.Database.CreateExecutionStrategy().ExecuteAsync(
                ct => context.Database.ExecuteSqlRawAsync("WAITFOR DELAY '00:00:10';", ct), cancel));
        var took = started.Elapsed;

        var timeout = Assert.IsType<TimeoutException>(failed.InnerException);
        // SqlClient answers a command cancelled by its token with a SqlException of client-side errors only, each
        // numbered 0 at class 11 ("A severe error occurred on the current command", "Operation cancelled by user").
        var cancelled = Assert.IsType<SqlException>(timeout.InnerException);
        Assert.All(cancelled.Errors.Cast<SqlError>(), e => Assert.Equal((0, (byte)11), (e.Number, e.Class)));
        Assert.True(took < TimeSpan.FromSeconds(8), $"the operation took {took}");
    }

    /// <summary>
    /// A save that waits on a lock the test holds, under a two-second budget: the strategy cancels it when the
    /// budget's time is up. EF Core wraps the cancelled command in a <see cref="DbUpdateException"/>; the cut is still
    /// recognised through that wrapper, so the save ends as retries run out, its last failure a
    /// <see cref="TimeoutException"/>, and writes nothing.
    /// </summary>
    [Fact]
    public async Task CancelledSaveIsATimeout()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.MigratedAsync(sql, "attempt_save", cancel);
        var policy = new RetryPolicy(
            Budget: TimeSpan.FromSeconds(2),
            ConnectCap: TimeSpan.FromSeconds(8),
            Delays: [TimeSpan.FromMilliseconds(100)],
            MaxRetryCount: 10,
            MinimumAttempt: TimeSpan.FromMilliseconds(500));

        await using (var holder = new SqlConnection(database.ConnectionString))
        {
            await holder.OpenAsync(cancel);
            await using var held = (SqlTransaction)await holder.BeginTransactionAsync(cancel);
            await using (var take = holder.CreateCommand())
            {
                take.Transaction = held;
                take.CommandText = "SELECT COUNT(*) FROM [Tenants] WITH (TABLOCKX, HOLDLOCK);";
                await take.ExecuteScalarAsync(cancel);
            }

            await using var context = new SettlementDbContext(new DbContextOptionsBuilder<SettlementDbContext>()
                .UseSettlementSqlServer(database.ConnectionString, policy, TimeProvider.System).Options);
            context.Tenants.Add(new Tenant
            {
                Id = Guid.NewGuid(),
                Key = "attempt-save",
                LegalName = "Example Waiting (synthetic)",
                RegistrationNumber = "T0000000000099",
            });

            var started = Stopwatch.StartNew();
            var failed = await Assert.ThrowsAsync<RetryLimitExceededException>(() => context.SaveChangesAsync(cancel));
            var took = started.Elapsed;

            var timeout = Assert.IsType<TimeoutException>(failed.InnerException);
            var wrapped = Assert.IsType<DbUpdateException>(timeout.InnerException);
            Assert.IsType<SqlException>(wrapped.InnerException);
            Assert.True(took < TimeSpan.FromSeconds(8), $"the save took {took}");
            await held.RollbackAsync(cancel);
        }

        await using var read = database.NewContext();
        Assert.Equal(0, await read.Tenants.CountAsync(cancel));
    }
}
