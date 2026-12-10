using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261208232925_Step18 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_Review_Product_ProductId",
            schema: "shop",
            table: "Review");

        migrationBuilder.DropPrimaryKey(
            name: "PK_Review",
            schema: "shop",
            table: "Review");

        migrationBuilder.RenameTable(
            name: "Review",
            schema: "shop",
            newName: "ProductReview",
            newSchema: "shop");

        migrationBuilder.RenameIndex(
            name: "IX_Review_ProductId",
            schema: "shop",
            table: "ProductReview",
            newName: "IX_ProductReview_ProductId");

        migrationBuilder.AddPrimaryKey(
            name: "PK_ProductReview",
            schema: "shop",
            table: "ProductReview",
            column: "Id");

        migrationBuilder.AddForeignKey(
            name: "FK_ProductReview_Product_ProductId",
            schema: "shop",
            table: "ProductReview",
            column: "ProductId",
            principalSchema: "shop",
            principalTable: "Product",
            principalColumn: "Id",
            onDelete: ReferentialAction.Cascade);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_ProductReview_Product_ProductId",
            schema: "shop",
            table: "ProductReview");

        migrationBuilder.DropPrimaryKey(
            name: "PK_ProductReview",
            schema: "shop",
            table: "ProductReview");

        migrationBuilder.RenameTable(
            name: "ProductReview",
            schema: "shop",
            newName: "Review",
            newSchema: "shop");

        migrationBuilder.RenameIndex(
            name: "IX_ProductReview_ProductId",
            schema: "shop",
            table: "Review",
            newName: "IX_Review_ProductId");

        migrationBuilder.AddPrimaryKey(
            name: "PK_Review",
            schema: "shop",
            table: "Review",
            column: "Id");

        migrationBuilder.AddForeignKey(
            name: "FK_Review_Product_ProductId",
            schema: "shop",
            table: "Review",
            column: "ProductId",
            principalSchema: "shop",
            principalTable: "Product",
            principalColumn: "Id",
            onDelete: ReferentialAction.Cascade);
    }
}
