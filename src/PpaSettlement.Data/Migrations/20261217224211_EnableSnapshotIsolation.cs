using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PpaSettlement.Data.Migrations
{
    /// <inheritdoc />
    public partial class EnableSnapshotIsolation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The settlement command reads its month at SNAPSHOT isolation, which the database must allow; the EF Core
            // model cannot express this setting, and Azure SQL Database has it on by default.
            migrationBuilder.Sql("ALTER DATABASE CURRENT SET ALLOW_SNAPSHOT_ISOLATION ON", suppressTransaction: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER DATABASE CURRENT SET ALLOW_SNAPSHOT_ISOLATION OFF", suppressTransaction: true);
        }
    }
}
