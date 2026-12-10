using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.Npgsql.Migrations;

/// <inheritdoc />
public partial class _20261208202641_Step10 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Legacy",
            schema: "shop",
            table: "Product");

        migrationBuilder.AddColumn<string>(
            name: "Sku",
            schema: "shop",
            table: "Product",
            type: "character varying(40)",
            maxLength: 40,
            nullable: true);

        migrationBuilder.UpdateData(
            schema: "shop",
            table: "Product",
            keyColumn: "Id",
            keyValue: 1,
            column: "Sku",
            value: null);

        migrationBuilder.UpdateData(
            schema: "shop",
            table: "Product",
            keyColumn: "Id",
            keyValue: 2,
            column: "Sku",
            value: null);

        migrationBuilder.CreateIndex(
            name: "IX_Product_Sku",
            schema: "shop",
            table: "Product",
            column: "Sku",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Product_Sku",
            schema: "shop",
            table: "Product");

        migrationBuilder.DropColumn(
            name: "Sku",
            schema: "shop",
            table: "Product");

        migrationBuilder.AddColumn<string>(
            name: "Legacy",
            schema: "shop",
            table: "Product",
            type: "character varying(50)",
            maxLength: 50,
            nullable: true);

        migrationBuilder.UpdateData(
            schema: "shop",
            table: "Product",
            keyColumn: "Id",
            keyValue: 1,
            column: "Legacy",
            value: null);

        migrationBuilder.UpdateData(
            schema: "shop",
            table: "Product",
            keyColumn: "Id",
            keyValue: 2,
            column: "Legacy",
            value: null);
    }
}
