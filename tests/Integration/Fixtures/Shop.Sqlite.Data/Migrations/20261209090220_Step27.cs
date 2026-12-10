using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.Sqlite.Data.Migrations;

/// <inheritdoc />
public partial class _20261209090220_Step27 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterTable(
            name: "Customer",
            comment: "Shop customers");

        migrationBuilder.AddColumn<string>(
            name: "Notes",
            table: "Customer",
            type: "TEXT",
            maxLength: 400,
            nullable: true,
            comment: "Free text from the support team");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Notes",
            table: "Customer");

        migrationBuilder.AlterTable(
            name: "Customer",
            oldComment: "Shop customers");
    }
}
