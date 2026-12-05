using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GreenHedges.HomeServer.Presents.Data.Migrations
{
    /// <inheritdoc />
    public partial class PurchaseOnlineDelivered : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "Delivered",
                table: "Purchases",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Online",
                table: "Purchases",
                type: "bit",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Delivered",
                table: "Purchases");

            migrationBuilder.DropColumn(
                name: "Online",
                table: "Purchases");
        }
    }
}
