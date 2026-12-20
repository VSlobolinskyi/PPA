using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using PpaSettlement.Data;

namespace PpaSettlement.Migrations;

/// <summary>
/// Makes the context at design time: for the migrations, the model conformance test and the tools that read the
/// model. Its server is under the reserved <c>.invalid</c> domain, so nothing made here can reach a database; a
/// running host passes its own options to <see cref="SettlementDbContext"/> instead.
/// </summary>
public sealed class SettlementDbContextFactory : IDesignTimeDbContextFactory<SettlementDbContext>
{
    public const string DesignTimeConnection = "Server=design-time.invalid;Database=PpaSettlement";

    public SettlementDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<SettlementDbContext>()
            .UseSqlServer(DesignTimeConnection, sql => sql.MigrationsAssembly(SettlementDbContext.MigrationsAssembly))
            .Options);
}
