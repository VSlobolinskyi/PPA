using System.Text;
using System.Text.Json;
using PpaSettlement.Data.Seeding;
using PpaSettlement.IntegrationTests.Fixtures;
using PpaSettlement.Testing;

namespace PpaSettlement.IntegrationTests.PinnedRuns;

/// <summary>
/// SPEC.md section 10: the demo month's file, which the page shows without asking the API, holds the seeded database's
/// own results.
/// </summary>
[Trait("Kind", "pinned-run")]
[Collection(SqlServerCollection.Name)]
public sealed class DemoMonthTests(SqlServerFixture sql)
{
    private const string CommittedFile = "src/PpaSettlement.Web/src/demo/demo-month.json";

    /// <summary>
    /// The committed file is, character for character, what the seed job's console writes from the shared seeded
    /// database. A failure names the first line that differs and the command that writes the file again.
    /// </summary>
    [Fact]
    public async Task DemoMonthFileMatchesTheSeededMonth()
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var context = sql.Seeded.NewContext();
        var read = await DemoMonth.ReadAsync(context, cancel);
        var committed = await CommittedAsync(cancel);

        if (committed != read)
        {
            var (was, now) = (committed.Split('\n'), read.Split('\n'));
            var line = Enumerable.Range(0, Math.Max(was.Length, now.Length))
                .First(i => was.ElementAtOrDefault(i) != now.ElementAtOrDefault(i));
            Assert.Fail(
                $"{CommittedFile} differs from the seeded database, first at line {line + 1}:\n"
                + $"committed: {JsonSerializer.Serialize(was.ElementAtOrDefault(line))}\n"
                + $"read:      {JsonSerializer.Serialize(now.ElementAtOrDefault(line))}\n"
                + "Where the numbers were meant to move, write the file again from a seeded database (AGENTS.md, \"The "
                + $"database and the seed job\"):\ndotnet run --project src/PpaSettlement.Seed -- --month-file {CommittedFile}");
        }
    }

    /// <summary>
    /// The file's 1,440 half-hours add up to the month totals <c>pinned-runs.json</c> holds for the same run, tenant
    /// A's second, the correction's: consumption, PPA, and by subtraction top-up and surplus.
    /// </summary>
    [Fact]
    public async Task DemoMonthHalfHoursAddUpToThePinnedRun()
    {
        var cancel = TestContext.Current.CancellationToken;
        using var file = JsonDocument.Parse(await CommittedAsync(cancel));
        using var pinned = JsonDocument.Parse(await File.ReadAllTextAsync(
            Path.Combine(AppContext.BaseDirectory, "PinnedRuns", "pinned-runs.json"), cancel));
        var run = pinned.RootElement.GetProperty("tenant-a").GetProperty("runs")[1];

        var halfHours = file.RootElement.GetProperty("halfHours").EnumerateArray().ToList();
        Assert.Equal(1_440, halfHours.Count);
        Assert.All(halfHours, h => Assert.Equal(3, h.GetArrayLength()));
        var (generation, consumption, ppa) = (Sum(0), Sum(1), Sum(2));

        Assert.Equal(PinnedSites("consumptionWh"), consumption);
        Assert.Equal(PinnedSites("ppaWh"), ppa);
        Assert.Equal(PinnedSites("topUpWh"), consumption - ppa);
        Assert.Equal(run.GetProperty("surplusWh").GetInt64(), generation - ppa);

        long Sum(int column) => halfHours.Sum(h => h[column].GetInt64());
        long PinnedSites(string name) =>
            run.GetProperty("sites").EnumerateObject().Sum(s => s.Value.GetProperty(name).GetInt64());
    }

    /// <summary>The file as committed, its bytes decoded and nothing normalised: a byte-order mark or a CRLF differs.</summary>
    private static async Task<string> CommittedAsync(CancellationToken cancel) =>
        Encoding.UTF8.GetString(await File.ReadAllBytesAsync(Path.Combine(RepositoryRoot.Find(), CommittedFile), cancel));
}
