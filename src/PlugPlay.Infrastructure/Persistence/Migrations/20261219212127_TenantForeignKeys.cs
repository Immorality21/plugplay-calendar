using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PlugPlay.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261219212127_TenantForeignKeys : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddForeignKey(
            name: "FK_Bookings_Tenants_TenantId",
            table: "Bookings",
            column: "TenantId",
            principalTable: "Tenants",
            principalColumn: "Id",
            onDelete: ReferentialAction.Cascade);

        migrationBuilder.AddForeignKey(
            name: "FK_OpeningHours_Tenants_TenantId",
            table: "OpeningHours",
            column: "TenantId",
            principalTable: "Tenants",
            principalColumn: "Id",
            onDelete: ReferentialAction.Cascade);

        migrationBuilder.AddForeignKey(
            name: "FK_Resources_Tenants_TenantId",
            table: "Resources",
            column: "TenantId",
            principalTable: "Tenants",
            principalColumn: "Id",
            onDelete: ReferentialAction.Cascade);

        migrationBuilder.AddForeignKey(
            name: "FK_Services_Tenants_TenantId",
            table: "Services",
            column: "TenantId",
            principalTable: "Tenants",
            principalColumn: "Id",
            onDelete: ReferentialAction.Cascade);

        migrationBuilder.AddForeignKey(
            name: "FK_TimeOff_Tenants_TenantId",
            table: "TimeOff",
            column: "TenantId",
            principalTable: "Tenants",
            principalColumn: "Id",
            onDelete: ReferentialAction.Cascade);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_Bookings_Tenants_TenantId",
            table: "Bookings");

        migrationBuilder.DropForeignKey(
            name: "FK_OpeningHours_Tenants_TenantId",
            table: "OpeningHours");

        migrationBuilder.DropForeignKey(
            name: "FK_Resources_Tenants_TenantId",
            table: "Resources");

        migrationBuilder.DropForeignKey(
            name: "FK_Services_Tenants_TenantId",
            table: "Services");

        migrationBuilder.DropForeignKey(
            name: "FK_TimeOff_Tenants_TenantId",
            table: "TimeOff");
    }
}
