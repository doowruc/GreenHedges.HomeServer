using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GreenHedges.HomeServer.VehicleManager.Data.Migrations
{
    /// <inheritdoc />
    public partial class ExpenseCategoriesAndTaxCover : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CoversMonths",
                table: "ExpenseLines",
                type: "int",
                nullable: true);

            // Parking & tolls and Cleaning are no longer categories (the cost of using a vehicle, not of having one);
            // any lines become Other. Tax lines so far covered a year.
            migrationBuilder.Sql("UPDATE ExpenseLines SET Category = 'Other' WHERE Category IN ('ParkingAndTolls', 'Cleaning');");
            migrationBuilder.Sql("UPDATE ExpenseLines SET CoversMonths = 12 WHERE Category = 'Tax';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CoversMonths",
                table: "ExpenseLines");
        }
    }
}
