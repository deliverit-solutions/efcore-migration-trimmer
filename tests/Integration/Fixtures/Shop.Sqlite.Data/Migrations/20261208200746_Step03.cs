using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Shop.Sqlite.Data.Migrations;

/// <inheritdoc />
public partial class _20261208200746_Step03 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.InsertData(
            table: "Product",
            columns: new[] { "Id", "Legacy", "Name", "Price" },
            values: new object[,]
            {
                { 1, null, "Pen", 1.50m },
                { 2, null, "Pencil", 0.50m },
                { 3, null, "Eraser", 0.30m }
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DeleteData(
            table: "Product",
            keyColumn: "Id",
            keyValue: 1);

        migrationBuilder.DeleteData(
            table: "Product",
            keyColumn: "Id",
            keyValue: 2);

        migrationBuilder.DeleteData(
            table: "Product",
            keyColumn: "Id",
            keyValue: 3);
    }
}
