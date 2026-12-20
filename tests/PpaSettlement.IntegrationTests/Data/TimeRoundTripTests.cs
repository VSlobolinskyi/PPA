using Microsoft.EntityFrameworkCore;
using PpaSettlement.Core.Time;
using PpaSettlement.Data.Entities;
using PpaSettlement.IntegrationTests.Fixtures;

namespace PpaSettlement.IntegrationTests.Data;

[Trait("Kind", "integration")]
[Collection(SqlServerCollection.Name)]
public sealed class TimeRoundTripTests(SqlServerFixture sql)
{
    /// <summary>
    /// Rule H1 on SQL Server: half-hour starts around November 2026's boundaries, written as UTC instants, are stored
    /// as those same UTC clock values and read back unchanged, as UTC.
    /// </summary>
    [Fact]
    public async Task IntervalsRoundTripAsUtc()
    {
        var cancel = TestContext.Current.CancellationToken;
        var november = new BillingMonth(2026, 11);
        DateTime[] starts =
        [
            november.StartUtc - HalfHour.Length, // 2026-10-31T14:30:00Z, October's last
            november.StartUtc,                   // 2026-10-31T15:00:00Z, November's first
            november.EndUtc - HalfHour.Length,   // 2026-11-30T14:30:00Z, November's last
            november.EndUtc,                     // 2026-11-30T15:00:00Z, December's first
        ];
        await using var database = await TestDatabase.MigratedAsync(sql, "time", cancel);

        var tenant = new Tenant
        {
            Id = Guid.NewGuid(),
            Key = "tenant-time",
            LegalName = "Time Test Retail",
            RegistrationNumber = "T0000000000000",
        };
        await using (var write = database.NewContext())
        {
            var plant = new Plant { Id = Guid.NewGuid(), TenantId = tenant.Id, Code = "time-P01" };
            write.Tenants.Add(tenant);
            write.Plants.Add(plant);
            write.GenerationReadings.AddRange(starts.Select((start, i) => new GenerationReading
            {
                Id = Guid.NewGuid(),
                TenantId = tenant.Id,
                PlantId = plant.Id,
                IntervalStartUtc = start,
                Version = 1,
                EnergyWh = 100 + i,
            }));
            await write.SaveChangesAsync(cancel);
        }

        await using var read = database.NewContext(tenant.Id);
        var readBack = await read.GenerationReadings.OrderBy(r => r.IntervalStartUtc)
            .Select(r => r.IntervalStartUtc).ToListAsync(cancel);
        var stored = await read.Database
            .SqlQueryRaw<string>(
                "SELECT CONVERT(varchar(19), IntervalStartUtc, 126) AS Value FROM GenerationReadings ORDER BY IntervalStartUtc")
            .ToListAsync(cancel);

        Assert.Equal(starts, readBack);
        Assert.All(readBack, r => Assert.Equal(DateTimeKind.Utc, r.Kind));
        Assert.Equal(["2026-10-31T14:30:00", "2026-10-31T15:00:00", "2026-11-30T14:30:00", "2026-11-30T15:00:00"], stored);
    }

    /// <summary>
    /// Rule H1 on write: a reading whose instant is <c>Local</c> or <c>Unspecified</c> is refused, naming its kind,
    /// and nothing is written. Its clock value is a valid half-hour start, so only the kind is wrong.
    /// </summary>
    [Theory]
    [InlineData(DateTimeKind.Local)]
    [InlineData(DateTimeKind.Unspecified)]
    public async Task NonUtcInstantNotWritten(DateTimeKind kind)
    {
        var cancel = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.MigratedAsync(sql, "nonutc", cancel);
        var tenant = new Tenant
        {
            Id = Guid.NewGuid(),
            Key = "tenant-nonutc",
            LegalName = "Time Test Retail",
            RegistrationNumber = "T0000000000002",
        };
        var plant = new Plant { Id = Guid.NewGuid(), TenantId = tenant.Id, Code = "nonutc-P01" };
        await using (var setup = database.NewContext())
        {
            setup.Tenants.Add(tenant);
            setup.Plants.Add(plant);
            await setup.SaveChangesAsync(cancel);
        }

        await using (var write = database.NewContext())
        {
            write.GenerationReadings.Add(new GenerationReading
            {
                Id = Guid.NewGuid(),
                TenantId = tenant.Id,
                PlantId = plant.Id,
                IntervalStartUtc = new DateTime(2026, 11, 1, 0, 0, 0, kind),
                Version = 1,
                EnergyWh = 100,
            });

            var refused = await Assert.ThrowsAnyAsync<Exception>(() => write.SaveChangesAsync(cancel));

            var reason = Assert.Single(Chain(refused).OfType<ArgumentException>());
            Assert.Contains($"A {kind} DateTime cannot be stored", reason.Message, StringComparison.Ordinal);
        }

        await using var read = database.NewContext(tenant.Id);
        Assert.Equal(0, await read.GenerationReadings.CountAsync(cancel));
    }

    private static IEnumerable<Exception> Chain(Exception? e)
    {
        for (; e is not null; e = e.InnerException)
        {
            yield return e;
        }
    }
}
