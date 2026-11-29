using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GreenHedges.HomeServer.Utilities.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddEnteredRateService : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_EnteredRates_AccountId_Utility_Kind_From",
                table: "EnteredRates");

            migrationBuilder.AddColumn<string>(
                name: "Service",
                table: "EnteredRates",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_EnteredRates_AccountId_Utility_Service_Kind_From",
                table: "EnteredRates",
                columns: new[] { "AccountId", "Utility", "Service", "Kind", "From" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_EnteredRates_AccountId_Utility_Service_Kind_From",
                table: "EnteredRates");

            migrationBuilder.DropColumn(
                name: "Service",
                table: "EnteredRates");

            migrationBuilder.CreateIndex(
                name: "IX_EnteredRates_AccountId_Utility_Kind_From",
                table: "EnteredRates",
                columns: new[] { "AccountId", "Utility", "Kind", "From" },
                unique: true);
        }
    }
}
