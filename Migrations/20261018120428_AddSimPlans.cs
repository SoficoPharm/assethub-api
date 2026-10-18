using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AssetHub.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddSimPlans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "SimPlanId",
                table: "Devices",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "SimPlans",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Carrier = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    PlanType = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Details = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SimPlans", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Devices_SimPlanId",
                table: "Devices",
                column: "SimPlanId");

            migrationBuilder.CreateIndex(
                name: "IX_SimPlans_Carrier_Name",
                table: "SimPlans",
                columns: new[] { "Carrier", "Name" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Devices_SimPlans_SimPlanId",
                table: "Devices",
                column: "SimPlanId",
                principalTable: "SimPlans",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Devices_SimPlans_SimPlanId",
                table: "Devices");

            migrationBuilder.DropTable(
                name: "SimPlans");

            migrationBuilder.DropIndex(
                name: "IX_Devices_SimPlanId",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "SimPlanId",
                table: "Devices");
        }
    }
}
