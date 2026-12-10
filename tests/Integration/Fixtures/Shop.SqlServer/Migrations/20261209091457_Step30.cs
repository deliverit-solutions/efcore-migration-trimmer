using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261209091457_Step30 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Keywords",
            schema: "shop",
            table: "Product",
            type: "nvarchar(max)",
            nullable: false,
            defaultValue: "[]");

        migrationBuilder.UpdateData(
            schema: "shop",
            table: "Product",
            keyColumn: "Id",
            keyValue: 1,
            column: "Keywords",
            value: "[]");

        migrationBuilder.UpdateData(
            schema: "shop",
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
            schema: "shop",
            table: "Product");
    }
}
