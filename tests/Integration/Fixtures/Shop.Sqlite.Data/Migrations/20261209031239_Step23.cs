using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.Sqlite.Data.Migrations;

/// <inheritdoc />
public partial class _20261209031239_Step23 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropUniqueConstraint(
            name: "AK_Tag_Name",
            table: "Tag");

        migrationBuilder.DropCheckConstraint(
            name: "CK_ProductReview_Rating",
            table: "ProductReview");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddUniqueConstraint(
            name: "AK_Tag_Name",
            table: "Tag",
            column: "Name");

        migrationBuilder.AddCheckConstraint(
            name: "CK_ProductReview_Rating",
            table: "ProductReview",
            sql: "\"Rating\" BETWEEN 1 AND 5");
    }
}
