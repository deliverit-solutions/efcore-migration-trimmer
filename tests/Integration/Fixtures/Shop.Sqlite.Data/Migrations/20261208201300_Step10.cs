using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.Sqlite.Data.Migrations;

/// <inheritdoc />
public partial class _20261208201300_Step10 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Legacy",
            table: "Product");

        migrationBuilder.AddColumn<string>(
            name: "Sku",
            table: "Product",
            type: "TEXT",
            maxLength: 40,
            nullable: true);

        migrationBuilder.UpdateData(
            table: "Product",
            keyColumn: "Id",
            keyValue: 1,
            column: "Sku",
            value: null);

        migrationBuilder.UpdateData(
            table: "Product",
            keyColumn: "Id",
            keyValue: 2,
            column: "Sku",
            value: null);

        migrationBuilder.CreateIndex(
            name: "IX_Product_Sku",
            table: "Product",
            column: "Sku",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Product_Sku",
            table: "Product");

        migrationBuilder.DropColumn(
            name: "Sku",
            table: "Product");

        migrationBuilder.AddColumn<string>(
            name: "Legacy",
            table: "Product",
            type: "TEXT",
            maxLength: 50,
            nullable: true);

        migrationBuilder.UpdateData(
            table: "Product",
            keyColumn: "Id",
            keyValue: 1,
            column: "Legacy",
            value: null);

        migrationBuilder.UpdateData(
            table: "Product",
            keyColumn: "Id",
            keyValue: 2,
            column: "Legacy",
            value: null);
    }
}
