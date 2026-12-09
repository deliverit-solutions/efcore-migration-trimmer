using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.Npgsql.Migrations;

/// <inheritdoc />
public partial class _20261208233034_Step15 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Color",
            schema: "shop",
            table: "Product",
            type: "character varying(30)",
            maxLength: 30,
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "WeightGrams",
            schema: "shop",
            table: "Product",
            type: "integer",
            nullable: true);

        migrationBuilder.UpdateData(
            schema: "shop",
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
            schema: "shop",
            table: "Product");

        migrationBuilder.DropColumn(
            name: "WeightGrams",
            schema: "shop",
            table: "Product");
    }
}
