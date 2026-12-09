using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261208202024_Step13 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Phone",
            schema: "shop",
            table: "Customer",
            type: "nvarchar(30)",
            maxLength: 30,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Phone",
            schema: "shop",
            table: "Customer");
    }
}
