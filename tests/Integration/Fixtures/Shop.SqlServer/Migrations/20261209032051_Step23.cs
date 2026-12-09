using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261209032051_Step23 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropUniqueConstraint(
            name: "AK_Tag_Name",
            schema: "shop",
            table: "Tag");

        migrationBuilder.DropCheckConstraint(
            name: "CK_ProductReview_Rating",
            schema: "shop",
            table: "ProductReview");

        migrationBuilder.DropSequence(
            name: "OrderNumbers",
            schema: "shop");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateSequence<int>(
            name: "OrderNumbers",
            schema: "shop",
            startValue: 5000L,
            incrementBy: 5);

        migrationBuilder.AddUniqueConstraint(
            name: "AK_Tag_Name",
            schema: "shop",
            table: "Tag",
            column: "Name");

        migrationBuilder.AddCheckConstraint(
            name: "CK_ProductReview_Rating",
            schema: "shop",
            table: "ProductReview",
            sql: "\"Rating\" BETWEEN 1 AND 5");
    }
}
