using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.Sqlite.Data.Migrations;

/// <inheritdoc />
public partial class _20261209031452_Step26 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Description",
            table: "Product",
            type: "TEXT",
            maxLength: 500,
            nullable: true);

        migrationBuilder.UpdateData(
            table: "Product",
            keyColumn: "Id",
            keyValue: 1,
            column: "Description",
            value: null);

        migrationBuilder.UpdateData(
            table: "Product",
            keyColumn: "Id",
            keyValue: 2,
            column: "Description",
            value: null);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Description",
            table: "Product");
    }
}
