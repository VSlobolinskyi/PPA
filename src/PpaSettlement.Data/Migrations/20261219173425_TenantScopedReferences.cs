using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PpaSettlement.Data.Migrations
{
    /// <inheritdoc />
    public partial class TenantScopedReferences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Allocations_SettlementRuns_SettlementRunId",
                table: "Allocations");

            migrationBuilder.DropForeignKey(
                name: "FK_Allocations_Sites_SiteId",
                table: "Allocations");

            migrationBuilder.DropForeignKey(
                name: "FK_Approvals_Invoices_InvoiceId",
                table: "Approvals");

            migrationBuilder.DropForeignKey(
                name: "FK_ConsumptionReadings_Sites_SiteId",
                table: "ConsumptionReadings");

            migrationBuilder.DropForeignKey(
                name: "FK_Contracts_Customers_CustomerId",
                table: "Contracts");

            migrationBuilder.DropForeignKey(
                name: "FK_Contracts_Plants_PlantId",
                table: "Contracts");

            migrationBuilder.DropForeignKey(
                name: "FK_Contracts_Sites_RemainderSiteId",
                table: "Contracts");

            migrationBuilder.DropForeignKey(
                name: "FK_FixedRatios_Sites_SiteId",
                table: "FixedRatios");

            migrationBuilder.DropForeignKey(
                name: "FK_GenerationReadings_Plants_PlantId",
                table: "GenerationReadings");

            migrationBuilder.DropForeignKey(
                name: "FK_InvoiceLines_Invoices_InvoiceId",
                table: "InvoiceLines");

            migrationBuilder.DropForeignKey(
                name: "FK_InvoiceLines_Sites_SiteId",
                table: "InvoiceLines");

            migrationBuilder.DropForeignKey(
                name: "FK_Invoices_Customers_CustomerId",
                table: "Invoices");

            migrationBuilder.DropForeignKey(
                name: "FK_Invoices_Invoices_CorrectsInvoiceId",
                table: "Invoices");

            migrationBuilder.DropForeignKey(
                name: "FK_Invoices_SettlementRuns_SettlementRunId",
                table: "Invoices");

            migrationBuilder.DropForeignKey(
                name: "FK_InvoiceTaxLines_Invoices_InvoiceId",
                table: "InvoiceTaxLines");

            migrationBuilder.DropForeignKey(
                name: "FK_SettlementIntervals_SettlementRuns_SettlementRunId",
                table: "SettlementIntervals");

            migrationBuilder.DropForeignKey(
                name: "FK_SettlementRuns_Customers_CustomerId",
                table: "SettlementRuns");

            migrationBuilder.DropForeignKey(
                name: "FK_Sites_Contracts_ContractId",
                table: "Sites");

            migrationBuilder.DropIndex(
                name: "IX_Sites_TenantId",
                table: "Sites");

            migrationBuilder.DropIndex(
                name: "IX_SettlementRuns_CustomerId",
                table: "SettlementRuns");

            migrationBuilder.DropIndex(
                name: "IX_SettlementRuns_TenantId",
                table: "SettlementRuns");

            migrationBuilder.DropIndex(
                name: "IX_SettlementIntervals_TenantId",
                table: "SettlementIntervals");

            migrationBuilder.DropIndex(
                name: "IX_InvoiceTaxLines_TenantId",
                table: "InvoiceTaxLines");

            migrationBuilder.DropIndex(
                name: "IX_Invoices_CorrectsInvoiceId",
                table: "Invoices");

            migrationBuilder.DropIndex(
                name: "IX_Invoices_CustomerId",
                table: "Invoices");

            migrationBuilder.DropIndex(
                name: "IX_Invoices_SettlementRunId",
                table: "Invoices");

            migrationBuilder.DropIndex(
                name: "IX_InvoiceLines_SiteId",
                table: "InvoiceLines");

            migrationBuilder.DropIndex(
                name: "IX_InvoiceLines_TenantId",
                table: "InvoiceLines");

            migrationBuilder.DropIndex(
                name: "IX_GenerationReadings_TenantId",
                table: "GenerationReadings");

            migrationBuilder.DropIndex(
                name: "IX_FixedRatios_TenantId",
                table: "FixedRatios");

            migrationBuilder.DropIndex(
                name: "IX_Contracts_PlantId",
                table: "Contracts");

            migrationBuilder.DropIndex(
                name: "IX_Contracts_RemainderSiteId",
                table: "Contracts");

            migrationBuilder.DropIndex(
                name: "IX_Contracts_TenantId",
                table: "Contracts");

            migrationBuilder.DropIndex(
                name: "IX_ConsumptionReadings_TenantId",
                table: "ConsumptionReadings");

            migrationBuilder.DropIndex(
                name: "IX_Approvals_TenantId",
                table: "Approvals");

            migrationBuilder.DropIndex(
                name: "IX_Allocations_SiteId",
                table: "Allocations");

            migrationBuilder.DropIndex(
                name: "IX_Allocations_TenantId",
                table: "Allocations");

            migrationBuilder.AddUniqueConstraint(
                name: "AK_Sites_ContractId_Id",
                table: "Sites",
                columns: new[] { "ContractId", "Id" });

            migrationBuilder.AddUniqueConstraint(
                name: "AK_Sites_TenantId_Id",
                table: "Sites",
                columns: new[] { "TenantId", "Id" });

            migrationBuilder.AddUniqueConstraint(
                name: "AK_SettlementRuns_TenantId_Id",
                table: "SettlementRuns",
                columns: new[] { "TenantId", "Id" });

            migrationBuilder.AddUniqueConstraint(
                name: "AK_Plants_TenantId_Id",
                table: "Plants",
                columns: new[] { "TenantId", "Id" });

            migrationBuilder.AddUniqueConstraint(
                name: "AK_Invoices_TenantId_Id",
                table: "Invoices",
                columns: new[] { "TenantId", "Id" });

            migrationBuilder.AddUniqueConstraint(
                name: "AK_Customers_TenantId_Id",
                table: "Customers",
                columns: new[] { "TenantId", "Id" });

            migrationBuilder.AddUniqueConstraint(
                name: "AK_Contracts_TenantId_Id",
                table: "Contracts",
                columns: new[] { "TenantId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Sites_TenantId_ContractId",
                table: "Sites",
                columns: new[] { "TenantId", "ContractId" });

            migrationBuilder.CreateIndex(
                name: "IX_SettlementRuns_TenantId_CustomerId",
                table: "SettlementRuns",
                columns: new[] { "TenantId", "CustomerId" });

            migrationBuilder.CreateIndex(
                name: "IX_SettlementIntervals_TenantId_SettlementRunId",
                table: "SettlementIntervals",
                columns: new[] { "TenantId", "SettlementRunId" });

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceTaxLines_TenantId_InvoiceId",
                table: "InvoiceTaxLines",
                columns: new[] { "TenantId", "InvoiceId" });

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_TenantId_CorrectsInvoiceId",
                table: "Invoices",
                columns: new[] { "TenantId", "CorrectsInvoiceId" });

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_TenantId_CustomerId",
                table: "Invoices",
                columns: new[] { "TenantId", "CustomerId" });

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_TenantId_SettlementRunId",
                table: "Invoices",
                columns: new[] { "TenantId", "SettlementRunId" });

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceLines_TenantId_InvoiceId",
                table: "InvoiceLines",
                columns: new[] { "TenantId", "InvoiceId" });

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceLines_TenantId_SiteId",
                table: "InvoiceLines",
                columns: new[] { "TenantId", "SiteId" });

            migrationBuilder.CreateIndex(
                name: "IX_GenerationReadings_TenantId_PlantId",
                table: "GenerationReadings",
                columns: new[] { "TenantId", "PlantId" });

            migrationBuilder.CreateIndex(
                name: "IX_FixedRatios_TenantId_SiteId",
                table: "FixedRatios",
                columns: new[] { "TenantId", "SiteId" });

            migrationBuilder.CreateIndex(
                name: "IX_Contracts_Id_RemainderSiteId",
                table: "Contracts",
                columns: new[] { "Id", "RemainderSiteId" });

            migrationBuilder.CreateIndex(
                name: "IX_Contracts_TenantId_CustomerId",
                table: "Contracts",
                columns: new[] { "TenantId", "CustomerId" });

            migrationBuilder.CreateIndex(
                name: "IX_Contracts_TenantId_PlantId",
                table: "Contracts",
                columns: new[] { "TenantId", "PlantId" });

            migrationBuilder.CreateIndex(
                name: "IX_ConsumptionReadings_TenantId_SiteId",
                table: "ConsumptionReadings",
                columns: new[] { "TenantId", "SiteId" });

            migrationBuilder.CreateIndex(
                name: "IX_Approvals_TenantId_InvoiceId",
                table: "Approvals",
                columns: new[] { "TenantId", "InvoiceId" });

            migrationBuilder.CreateIndex(
                name: "IX_Allocations_TenantId_SettlementRunId",
                table: "Allocations",
                columns: new[] { "TenantId", "SettlementRunId" });

            migrationBuilder.CreateIndex(
                name: "IX_Allocations_TenantId_SiteId",
                table: "Allocations",
                columns: new[] { "TenantId", "SiteId" });

            migrationBuilder.AddForeignKey(
                name: "FK_Allocations_SettlementRuns_TenantId_SettlementRunId",
                table: "Allocations",
                columns: new[] { "TenantId", "SettlementRunId" },
                principalTable: "SettlementRuns",
                principalColumns: new[] { "TenantId", "Id" });

            migrationBuilder.AddForeignKey(
                name: "FK_Allocations_Sites_TenantId_SiteId",
                table: "Allocations",
                columns: new[] { "TenantId", "SiteId" },
                principalTable: "Sites",
                principalColumns: new[] { "TenantId", "Id" });

            migrationBuilder.AddForeignKey(
                name: "FK_Approvals_Invoices_TenantId_InvoiceId",
                table: "Approvals",
                columns: new[] { "TenantId", "InvoiceId" },
                principalTable: "Invoices",
                principalColumns: new[] { "TenantId", "Id" });

            migrationBuilder.AddForeignKey(
                name: "FK_ConsumptionReadings_Sites_TenantId_SiteId",
                table: "ConsumptionReadings",
                columns: new[] { "TenantId", "SiteId" },
                principalTable: "Sites",
                principalColumns: new[] { "TenantId", "Id" });

            migrationBuilder.AddForeignKey(
                name: "FK_Contracts_Customers_TenantId_CustomerId",
                table: "Contracts",
                columns: new[] { "TenantId", "CustomerId" },
                principalTable: "Customers",
                principalColumns: new[] { "TenantId", "Id" });

            migrationBuilder.AddForeignKey(
                name: "FK_Contracts_Plants_TenantId_PlantId",
                table: "Contracts",
                columns: new[] { "TenantId", "PlantId" },
                principalTable: "Plants",
                principalColumns: new[] { "TenantId", "Id" });

            migrationBuilder.AddForeignKey(
                name: "FK_Contracts_Sites_Id_RemainderSiteId",
                table: "Contracts",
                columns: new[] { "Id", "RemainderSiteId" },
                principalTable: "Sites",
                principalColumns: new[] { "ContractId", "Id" });

            migrationBuilder.AddForeignKey(
                name: "FK_FixedRatios_Sites_TenantId_SiteId",
                table: "FixedRatios",
                columns: new[] { "TenantId", "SiteId" },
                principalTable: "Sites",
                principalColumns: new[] { "TenantId", "Id" });

            migrationBuilder.AddForeignKey(
                name: "FK_GenerationReadings_Plants_TenantId_PlantId",
                table: "GenerationReadings",
                columns: new[] { "TenantId", "PlantId" },
                principalTable: "Plants",
                principalColumns: new[] { "TenantId", "Id" });

            migrationBuilder.AddForeignKey(
                name: "FK_InvoiceLines_Invoices_TenantId_InvoiceId",
                table: "InvoiceLines",
                columns: new[] { "TenantId", "InvoiceId" },
                principalTable: "Invoices",
                principalColumns: new[] { "TenantId", "Id" });

            migrationBuilder.AddForeignKey(
                name: "FK_InvoiceLines_Sites_TenantId_SiteId",
                table: "InvoiceLines",
                columns: new[] { "TenantId", "SiteId" },
                principalTable: "Sites",
                principalColumns: new[] { "TenantId", "Id" });

            migrationBuilder.AddForeignKey(
                name: "FK_Invoices_Customers_TenantId_CustomerId",
                table: "Invoices",
                columns: new[] { "TenantId", "CustomerId" },
                principalTable: "Customers",
                principalColumns: new[] { "TenantId", "Id" });

            migrationBuilder.AddForeignKey(
                name: "FK_Invoices_Invoices_TenantId_CorrectsInvoiceId",
                table: "Invoices",
                columns: new[] { "TenantId", "CorrectsInvoiceId" },
                principalTable: "Invoices",
                principalColumns: new[] { "TenantId", "Id" });

            migrationBuilder.AddForeignKey(
                name: "FK_Invoices_SettlementRuns_TenantId_SettlementRunId",
                table: "Invoices",
                columns: new[] { "TenantId", "SettlementRunId" },
                principalTable: "SettlementRuns",
                principalColumns: new[] { "TenantId", "Id" });

            migrationBuilder.AddForeignKey(
                name: "FK_InvoiceTaxLines_Invoices_TenantId_InvoiceId",
                table: "InvoiceTaxLines",
                columns: new[] { "TenantId", "InvoiceId" },
                principalTable: "Invoices",
                principalColumns: new[] { "TenantId", "Id" });

            migrationBuilder.AddForeignKey(
                name: "FK_SettlementIntervals_SettlementRuns_TenantId_SettlementRunId",
                table: "SettlementIntervals",
                columns: new[] { "TenantId", "SettlementRunId" },
                principalTable: "SettlementRuns",
                principalColumns: new[] { "TenantId", "Id" });

            migrationBuilder.AddForeignKey(
                name: "FK_SettlementRuns_Customers_TenantId_CustomerId",
                table: "SettlementRuns",
                columns: new[] { "TenantId", "CustomerId" },
                principalTable: "Customers",
                principalColumns: new[] { "TenantId", "Id" });

            migrationBuilder.AddForeignKey(
                name: "FK_Sites_Contracts_TenantId_ContractId",
                table: "Sites",
                columns: new[] { "TenantId", "ContractId" },
                principalTable: "Contracts",
                principalColumns: new[] { "TenantId", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Allocations_SettlementRuns_TenantId_SettlementRunId",
                table: "Allocations");

            migrationBuilder.DropForeignKey(
                name: "FK_Allocations_Sites_TenantId_SiteId",
                table: "Allocations");

            migrationBuilder.DropForeignKey(
                name: "FK_Approvals_Invoices_TenantId_InvoiceId",
                table: "Approvals");

            migrationBuilder.DropForeignKey(
                name: "FK_ConsumptionReadings_Sites_TenantId_SiteId",
                table: "ConsumptionReadings");

            migrationBuilder.DropForeignKey(
                name: "FK_Contracts_Customers_TenantId_CustomerId",
                table: "Contracts");

            migrationBuilder.DropForeignKey(
                name: "FK_Contracts_Plants_TenantId_PlantId",
                table: "Contracts");

            migrationBuilder.DropForeignKey(
                name: "FK_Contracts_Sites_Id_RemainderSiteId",
                table: "Contracts");

            migrationBuilder.DropForeignKey(
                name: "FK_FixedRatios_Sites_TenantId_SiteId",
                table: "FixedRatios");

            migrationBuilder.DropForeignKey(
                name: "FK_GenerationReadings_Plants_TenantId_PlantId",
                table: "GenerationReadings");

            migrationBuilder.DropForeignKey(
                name: "FK_InvoiceLines_Invoices_TenantId_InvoiceId",
                table: "InvoiceLines");

            migrationBuilder.DropForeignKey(
                name: "FK_InvoiceLines_Sites_TenantId_SiteId",
                table: "InvoiceLines");

            migrationBuilder.DropForeignKey(
                name: "FK_Invoices_Customers_TenantId_CustomerId",
                table: "Invoices");

            migrationBuilder.DropForeignKey(
                name: "FK_Invoices_Invoices_TenantId_CorrectsInvoiceId",
                table: "Invoices");

            migrationBuilder.DropForeignKey(
                name: "FK_Invoices_SettlementRuns_TenantId_SettlementRunId",
                table: "Invoices");

            migrationBuilder.DropForeignKey(
                name: "FK_InvoiceTaxLines_Invoices_TenantId_InvoiceId",
                table: "InvoiceTaxLines");

            migrationBuilder.DropForeignKey(
                name: "FK_SettlementIntervals_SettlementRuns_TenantId_SettlementRunId",
                table: "SettlementIntervals");

            migrationBuilder.DropForeignKey(
                name: "FK_SettlementRuns_Customers_TenantId_CustomerId",
                table: "SettlementRuns");

            migrationBuilder.DropForeignKey(
                name: "FK_Sites_Contracts_TenantId_ContractId",
                table: "Sites");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Sites_ContractId_Id",
                table: "Sites");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Sites_TenantId_Id",
                table: "Sites");

            migrationBuilder.DropIndex(
                name: "IX_Sites_TenantId_ContractId",
                table: "Sites");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_SettlementRuns_TenantId_Id",
                table: "SettlementRuns");

            migrationBuilder.DropIndex(
                name: "IX_SettlementRuns_TenantId_CustomerId",
                table: "SettlementRuns");

            migrationBuilder.DropIndex(
                name: "IX_SettlementIntervals_TenantId_SettlementRunId",
                table: "SettlementIntervals");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Plants_TenantId_Id",
                table: "Plants");

            migrationBuilder.DropIndex(
                name: "IX_InvoiceTaxLines_TenantId_InvoiceId",
                table: "InvoiceTaxLines");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Invoices_TenantId_Id",
                table: "Invoices");

            migrationBuilder.DropIndex(
                name: "IX_Invoices_TenantId_CorrectsInvoiceId",
                table: "Invoices");

            migrationBuilder.DropIndex(
                name: "IX_Invoices_TenantId_CustomerId",
                table: "Invoices");

            migrationBuilder.DropIndex(
                name: "IX_Invoices_TenantId_SettlementRunId",
                table: "Invoices");

            migrationBuilder.DropIndex(
                name: "IX_InvoiceLines_TenantId_InvoiceId",
                table: "InvoiceLines");

            migrationBuilder.DropIndex(
                name: "IX_InvoiceLines_TenantId_SiteId",
                table: "InvoiceLines");

            migrationBuilder.DropIndex(
                name: "IX_GenerationReadings_TenantId_PlantId",
                table: "GenerationReadings");

            migrationBuilder.DropIndex(
                name: "IX_FixedRatios_TenantId_SiteId",
                table: "FixedRatios");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Customers_TenantId_Id",
                table: "Customers");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Contracts_TenantId_Id",
                table: "Contracts");

            migrationBuilder.DropIndex(
                name: "IX_Contracts_Id_RemainderSiteId",
                table: "Contracts");

            migrationBuilder.DropIndex(
                name: "IX_Contracts_TenantId_CustomerId",
                table: "Contracts");

            migrationBuilder.DropIndex(
                name: "IX_Contracts_TenantId_PlantId",
                table: "Contracts");

            migrationBuilder.DropIndex(
                name: "IX_ConsumptionReadings_TenantId_SiteId",
                table: "ConsumptionReadings");

            migrationBuilder.DropIndex(
                name: "IX_Approvals_TenantId_InvoiceId",
                table: "Approvals");

            migrationBuilder.DropIndex(
                name: "IX_Allocations_TenantId_SettlementRunId",
                table: "Allocations");

            migrationBuilder.DropIndex(
                name: "IX_Allocations_TenantId_SiteId",
                table: "Allocations");

            migrationBuilder.CreateIndex(
                name: "IX_Sites_TenantId",
                table: "Sites",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_SettlementRuns_CustomerId",
                table: "SettlementRuns",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_SettlementRuns_TenantId",
                table: "SettlementRuns",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_SettlementIntervals_TenantId",
                table: "SettlementIntervals",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceTaxLines_TenantId",
                table: "InvoiceTaxLines",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_CorrectsInvoiceId",
                table: "Invoices",
                column: "CorrectsInvoiceId");

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_CustomerId",
                table: "Invoices",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_SettlementRunId",
                table: "Invoices",
                column: "SettlementRunId");

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceLines_SiteId",
                table: "InvoiceLines",
                column: "SiteId");

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceLines_TenantId",
                table: "InvoiceLines",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_GenerationReadings_TenantId",
                table: "GenerationReadings",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_FixedRatios_TenantId",
                table: "FixedRatios",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_Contracts_PlantId",
                table: "Contracts",
                column: "PlantId");

            migrationBuilder.CreateIndex(
                name: "IX_Contracts_RemainderSiteId",
                table: "Contracts",
                column: "RemainderSiteId");

            migrationBuilder.CreateIndex(
                name: "IX_Contracts_TenantId",
                table: "Contracts",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_ConsumptionReadings_TenantId",
                table: "ConsumptionReadings",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_Approvals_TenantId",
                table: "Approvals",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_Allocations_SiteId",
                table: "Allocations",
                column: "SiteId");

            migrationBuilder.CreateIndex(
                name: "IX_Allocations_TenantId",
                table: "Allocations",
                column: "TenantId");

            migrationBuilder.AddForeignKey(
                name: "FK_Allocations_SettlementRuns_SettlementRunId",
                table: "Allocations",
                column: "SettlementRunId",
                principalTable: "SettlementRuns",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Allocations_Sites_SiteId",
                table: "Allocations",
                column: "SiteId",
                principalTable: "Sites",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Approvals_Invoices_InvoiceId",
                table: "Approvals",
                column: "InvoiceId",
                principalTable: "Invoices",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_ConsumptionReadings_Sites_SiteId",
                table: "ConsumptionReadings",
                column: "SiteId",
                principalTable: "Sites",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Contracts_Customers_CustomerId",
                table: "Contracts",
                column: "CustomerId",
                principalTable: "Customers",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Contracts_Plants_PlantId",
                table: "Contracts",
                column: "PlantId",
                principalTable: "Plants",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Contracts_Sites_RemainderSiteId",
                table: "Contracts",
                column: "RemainderSiteId",
                principalTable: "Sites",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_FixedRatios_Sites_SiteId",
                table: "FixedRatios",
                column: "SiteId",
                principalTable: "Sites",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_GenerationReadings_Plants_PlantId",
                table: "GenerationReadings",
                column: "PlantId",
                principalTable: "Plants",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_InvoiceLines_Invoices_InvoiceId",
                table: "InvoiceLines",
                column: "InvoiceId",
                principalTable: "Invoices",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_InvoiceLines_Sites_SiteId",
                table: "InvoiceLines",
                column: "SiteId",
                principalTable: "Sites",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Invoices_Customers_CustomerId",
                table: "Invoices",
                column: "CustomerId",
                principalTable: "Customers",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Invoices_Invoices_CorrectsInvoiceId",
                table: "Invoices",
                column: "CorrectsInvoiceId",
                principalTable: "Invoices",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Invoices_SettlementRuns_SettlementRunId",
                table: "Invoices",
                column: "SettlementRunId",
                principalTable: "SettlementRuns",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_InvoiceTaxLines_Invoices_InvoiceId",
                table: "InvoiceTaxLines",
                column: "InvoiceId",
                principalTable: "Invoices",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_SettlementIntervals_SettlementRuns_SettlementRunId",
                table: "SettlementIntervals",
                column: "SettlementRunId",
                principalTable: "SettlementRuns",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_SettlementRuns_Customers_CustomerId",
                table: "SettlementRuns",
                column: "CustomerId",
                principalTable: "Customers",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Sites_Contracts_ContractId",
                table: "Sites",
                column: "ContractId",
                principalTable: "Contracts",
                principalColumn: "Id");
        }
    }
}
