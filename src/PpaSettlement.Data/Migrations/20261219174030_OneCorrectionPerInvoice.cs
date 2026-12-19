using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PpaSettlement.Data.Migrations
{
    /// <inheritdoc />
    public partial class OneCorrectionPerInvoice : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Invoices_CorrectsInvoiceId",
                table: "Invoices",
                column: "CorrectsInvoiceId",
                unique: true,
                filter: "[CorrectsInvoiceId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Invoices_CorrectsInvoiceId",
                table: "Invoices");
        }
    }
}
