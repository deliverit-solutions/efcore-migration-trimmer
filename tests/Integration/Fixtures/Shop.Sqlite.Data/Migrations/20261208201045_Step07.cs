using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.Sqlite.Data.Migrations;

/// <inheritdoc />
public partial class _20261208201045_Step07 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DeleteData(
            table: "Product",
            keyColumn: "Id",
            keyValue: 3);

        migrationBuilder.UpdateData(
            table: "Product",
            keyColumn: "Id",
            keyValue: 1,
            column: "Price",
            value: 2.00m);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.UpdateData(
            table: "Product",
            keyColumn: "Id",
            keyValue: 1,
            column: "Price",
            value: 1.50m);

        migrationBuilder.InsertData(
            table: "Product",
            columns: new[] { "Id", "Legacy", "Name", "Price" },
            values: new object[] { 3, null, "Eraser", 0.30m });
    }
}
