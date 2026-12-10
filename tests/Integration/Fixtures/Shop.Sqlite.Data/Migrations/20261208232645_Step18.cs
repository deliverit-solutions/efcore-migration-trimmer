using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.Sqlite.Data.Migrations;

/// <inheritdoc />
public partial class _20261208232645_Step18 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_Review_Product_ProductId",
            table: "Review");

        migrationBuilder.DropPrimaryKey(
            name: "PK_Review",
            table: "Review");

        migrationBuilder.RenameTable(
            name: "Review",
            newName: "ProductReview");

        migrationBuilder.RenameIndex(
            name: "IX_Review_ProductId",
            table: "ProductReview",
            newName: "IX_ProductReview_ProductId");

        migrationBuilder.AddPrimaryKey(
            name: "PK_ProductReview",
            table: "ProductReview",
            column: "Id");

        migrationBuilder.AddForeignKey(
            name: "FK_ProductReview_Product_ProductId",
            table: "ProductReview",
            column: "ProductId",
            principalTable: "Product",
            principalColumn: "Id",
            onDelete: ReferentialAction.Cascade);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_ProductReview_Product_ProductId",
            table: "ProductReview");

        migrationBuilder.DropPrimaryKey(
            name: "PK_ProductReview",
            table: "ProductReview");

        migrationBuilder.RenameTable(
            name: "ProductReview",
            newName: "Review");

        migrationBuilder.RenameIndex(
            name: "IX_ProductReview_ProductId",
            table: "Review",
            newName: "IX_Review_ProductId");

        migrationBuilder.AddPrimaryKey(
            name: "PK_Review",
            table: "Review",
            column: "Id");

        migrationBuilder.AddForeignKey(
            name: "FK_Review_Product_ProductId",
            table: "Review",
            column: "ProductId",
            principalTable: "Product",
            principalColumn: "Id",
            onDelete: ReferentialAction.Cascade);
    }
}
