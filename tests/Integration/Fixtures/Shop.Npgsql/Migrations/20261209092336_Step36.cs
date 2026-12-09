using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.Npgsql.Migrations;

/// <inheritdoc />
public partial class _20261209092336_Step36 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Product_Sku",
            schema: "shop",
            table: "Product");

        migrationBuilder.DropIndex(
            name: "IX_Order_CustomerId",
            schema: "shop",
            table: "Order");

        migrationBuilder.CreateIndex(
            name: "IX_Product_Keywords",
            schema: "shop",
            table: "Product",
            column: "Keywords")
            .Annotation("Npgsql:IndexMethod", "gin");

        migrationBuilder.CreateIndex(
            name: "IX_Product_Sku",
            schema: "shop",
            table: "Product",
            column: "Sku",
            unique: true)
            .Annotation("Npgsql:NullsDistinct", false);

        migrationBuilder.CreateIndex(
            name: "IX_Order_CustomerId",
            schema: "shop",
            table: "Order",
            column: "CustomerId")
            .Annotation("Npgsql:IndexInclude", new[] { "CreatedAt" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Product_Keywords",
            schema: "shop",
            table: "Product");

        migrationBuilder.DropIndex(
            name: "IX_Product_Sku",
            schema: "shop",
            table: "Product");

        migrationBuilder.DropIndex(
            name: "IX_Order_CustomerId",
            schema: "shop",
            table: "Order");

        migrationBuilder.CreateIndex(
            name: "IX_Product_Sku",
            schema: "shop",
            table: "Product",
            column: "Sku",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Order_CustomerId",
            schema: "shop",
            table: "Order",
            column: "CustomerId");
    }
}
