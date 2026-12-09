using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.Sqlite.Data.Migrations;

/// <inheritdoc />
public partial class _20261209090436_Step30 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Keywords",
            table: "Product",
            type: "TEXT",
            nullable: false,
            defaultValue: "[]");

        migrationBuilder.UpdateData(
            table: "Product",
            keyColumn: "Id",
            keyValue: 1,
            column: "Keywords",
            value: "[]");

        migrationBuilder.UpdateData(
            table: "Product",
            keyColumn: "Id",
            keyValue: 2,
            column: "Keywords",
            value: "[]");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Keywords",
            table: "Product");
    }
}
