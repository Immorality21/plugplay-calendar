using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PlugPlay.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261219212258_RemoveServicePricing : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Currency",
            table: "Services");

        migrationBuilder.DropColumn(
            name: "PriceMinorUnits",
            table: "Services");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Currency",
            table: "Services",
            type: "character varying(3)",
            maxLength: 3,
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<int>(
            name: "PriceMinorUnits",
            table: "Services",
            type: "integer",
            nullable: true);
    }
}
