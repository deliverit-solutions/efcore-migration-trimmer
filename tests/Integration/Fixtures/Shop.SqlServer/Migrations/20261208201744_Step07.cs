using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261208201744_Step07 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DeleteData(
            schema: "shop",
            table: "Product",
            keyColumn: "Id",
            keyValue: 3);

        migrationBuilder.UpdateData(
            schema: "shop",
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
            schema: "shop",
            table: "Product",
            keyColumn: "Id",
            keyValue: 1,
            column: "Price",
            value: 1.50m);

        migrationBuilder.InsertData(
            schema: "shop",
            table: "Product",
            columns: new[] { "Id", "Legacy", "Name", "Price" },
            values: new object[] { 3, null, "Eraser", 0.30m });
    }
}
