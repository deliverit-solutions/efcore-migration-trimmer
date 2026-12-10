using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.Sqlite.Data.Migrations;

/// <inheritdoc />
public partial class _20261209030942_Step19 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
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

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropUniqueConstraint(
            name: "AK_Tag_Name",
            table: "Tag");

        migrationBuilder.DropCheckConstraint(
            name: "CK_ProductReview_Rating",
            table: "ProductReview");
    }
}
