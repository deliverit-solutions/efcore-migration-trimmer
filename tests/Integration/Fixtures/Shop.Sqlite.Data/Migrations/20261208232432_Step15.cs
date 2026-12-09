using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.Sqlite.Data.Migrations;

/// <inheritdoc />
public partial class _20261208232432_Step15 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Color",
            table: "Product",
            type: "TEXT",
            maxLength: 30,
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "WeightGrams",
            table: "Product",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.UpdateData(
            table: "Product",
            keyColumn: "Id",
            keyValue: 1,
            columns: new[] { "Color", "WeightGrams" },
            values: new object[] { "Blue", 12 });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Color",
            table: "Product");

        migrationBuilder.DropColumn(
            name: "WeightGrams",
            table: "Product");
    }
}
