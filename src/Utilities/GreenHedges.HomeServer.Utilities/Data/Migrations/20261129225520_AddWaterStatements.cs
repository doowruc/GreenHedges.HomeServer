using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GreenHedges.HomeServer.Utilities.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddWaterStatements : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Energy lines are now usage lines (kWh of energy or m³ of water).
            migrationBuilder.Sql("UPDATE StatementLines SET Kind = 'Usage' WHERE Kind = 'Energy'");

            migrationBuilder.RenameColumn(
                name: "Kwh",
                table: "StatementLines",
                newName: "Units");

            migrationBuilder.AddColumn<decimal>(
                name: "ReturnToSewer",
                table: "Statements",
                type: "decimal(5,2)",
                precision: 5,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Service",
                table: "StatementLines",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("UPDATE StatementLines SET Kind = 'Energy' WHERE Kind = 'Usage'");

            migrationBuilder.DropColumn(
                name: "ReturnToSewer",
                table: "Statements");

            migrationBuilder.DropColumn(
                name: "Service",
                table: "StatementLines");

            migrationBuilder.RenameColumn(
                name: "Units",
                table: "StatementLines",
                newName: "Kwh");
        }
    }
}
