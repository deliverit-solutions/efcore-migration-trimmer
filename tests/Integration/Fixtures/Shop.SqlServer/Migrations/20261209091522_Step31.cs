using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261209091522_Step31 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Lines",
            schema: "shop",
            table: "Order",
            type: "nvarchar(max)",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Lines",
            schema: "shop",
            table: "Order");
    }
}
