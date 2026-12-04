using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GreenHedges.HomeServer.VehicleManager.Data.Migrations
{
    /// <inheritdoc />
    public partial class LinkExpensesToServices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ServiceRecordId",
                table: "Expenses",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Expenses_ServiceRecordId",
                table: "Expenses",
                column: "ServiceRecordId");

            migrationBuilder.AddForeignKey(
                name: "FK_Expenses_ServiceRecords_ServiceRecordId",
                table: "Expenses",
                column: "ServiceRecordId",
                principalTable: "ServiceRecords",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Expenses_ServiceRecords_ServiceRecordId",
                table: "Expenses");

            migrationBuilder.DropIndex(
                name: "IX_Expenses_ServiceRecordId",
                table: "Expenses");

            migrationBuilder.DropColumn(
                name: "ServiceRecordId",
                table: "Expenses");
        }
    }
}
