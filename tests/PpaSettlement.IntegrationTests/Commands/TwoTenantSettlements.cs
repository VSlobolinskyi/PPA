using PpaSettlement.Data.Commands;
using PpaSettlement.Data.Resilience;
using PpaSettlement.IntegrationTests.Fixtures;
using static PpaSettlement.IntegrationTests.Commands.MonthOfReadings;

namespace PpaSettlement.IntegrationTests.Commands;

/// <summary>
/// Two tenants' settlements of one month, one held while the other runs: a seeded database with tenant A's and tenant
/// B's months written through the reading command, and tenant B's settlement on a host of its own, whose session a
/// hold watches for a wait on a lock. A test builds its own hold, with <see cref="StartB"/> as the command it starts,
/// on a host of tenant A's, then settles tenant A through <see cref="SettleAsync"/>.
/// </summary>
internal sealed class TwoTenantSettlements : IAsyncDisposable
{
    private Task<CommandResult<Guid>>? _runB;

    private TwoTenantSettlements(
        TestDatabase database, Seeded.TenantIds a, Seeded.TenantIds b, SessionOf session, CommandHost tenantB)
    {
        Database = database;
        A = a;
        B = b;
        Session = session;
        TenantB = tenantB;
    }

    public TestDatabase Database { get; }

    public Seeded.TenantIds A { get; }

    public Seeded.TenantIds B { get; }

    /// <summary>The session of tenant B's host, which the hold watches.</summary>
    public SessionOf Session { get; }

    /// <summary>Tenant B's host, on its own connections.</summary>
    public CommandHost TenantB { get; }

    /// <summary>
    /// A database seeded as <paramref name="name"/>, with both tenants' months written, and tenant B's host on
    /// <paramref name="retry"/>.
    /// </summary>
    public static async Task<TwoTenantSettlements> WrittenAsync(
        SqlServerFixture sql, string name, RetryPolicy retry, CancellationToken cancel)
    {
        var database = await TestDatabase.SeededAsync(sql, name, cancel);
        try
        {
            var a = Seeded.Tenant("tenant-a");
            var b = Seeded.Tenant("tenant-b");
            await using (var readings = new CommandHost(database))
            {
                await WriteMonthAsync(readings, a, await SitesAsync(database, a.Id, cancel), 1_000, [400, 700, 200], cancel);
                await WriteMonthAsync(readings, b, await SitesAsync(database, b.Id, cancel), 1_001, [600, 250, 400], cancel);
            }
            var session = new SessionOf();
            return new TwoTenantSettlements(database, a, b, session, new CommandHost(database, retry, session));
        }
        catch
        {
            await database.DisposeAsync();
            throw;
        }
    }

    /// <summary>Starts tenant B's settlement of the month on its host: the command a hold starts, once.</summary>
    public Task StartB() =>
        _runB = TenantB.SendAsync(new SettlementCommand(B.Id, B.Customer, November.FirstDay), CancellationToken.None);

    /// <summary>
    /// Settles tenant A's month on <paramref name="host"/>, whose hold starts tenant B's, then waits for the hold's
    /// other command (<paramref name="other"/>, read once A's answer is in) and for tenant B's answer.
    /// </summary>
    public async Task<(CommandResult<Guid> A, CommandResult<Guid> B)> SettleAsync(
        CommandHost host, Func<Task?> other, CancellationToken cancel)
    {
        var runA = await host.SendAsync(new SettlementCommand(A.Id, A.Customer, November.FirstDay), cancel);
        await other()!;
        return (runA, await _runB!);
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await TenantB.DisposeAsync();
        }
        finally
        {
            await Database.DisposeAsync();
        }
    }
}
