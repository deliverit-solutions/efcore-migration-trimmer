using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.Npgsql.Migrations;

/// <inheritdoc />
public partial class _20261209102939_Step39 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "Rating",
            schema: "shop",
            table: "Supplier",
            type: "integer",
            nullable: false,
            defaultValue: 0);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Rating",
            schema: "shop",
            table: "Supplier");
    }
}
