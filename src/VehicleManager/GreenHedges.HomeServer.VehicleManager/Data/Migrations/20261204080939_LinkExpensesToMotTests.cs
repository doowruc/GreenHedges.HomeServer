using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GreenHedges.HomeServer.VehicleManager.Data.Migrations
{
    /// <inheritdoc />
    public partial class LinkExpensesToMotTests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "MotTestId",
                table: "Expenses",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Expenses_MotTestId",
                table: "Expenses",
                column: "MotTestId");

            migrationBuilder.AddForeignKey(
                name: "FK_Expenses_MotTests_MotTestId",
                table: "Expenses",
                column: "MotTestId",
                principalTable: "MotTests",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Expenses_MotTests_MotTestId",
                table: "Expenses");

            migrationBuilder.DropIndex(
                name: "IX_Expenses_MotTestId",
                table: "Expenses");

            migrationBuilder.DropColumn(
                name: "MotTestId",
                table: "Expenses");
        }
    }
}
