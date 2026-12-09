using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.Npgsql.Migrations;

/// <inheritdoc />
public partial class _20261209091954_Step27 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterTable(
            name: "Customer",
            schema: "shop",
            comment: "Shop customers");

        migrationBuilder.AddColumn<string>(
            name: "Notes",
            schema: "shop",
            table: "Customer",
            type: "character varying(400)",
            maxLength: 400,
            nullable: true,
            comment: "Free text from the support team");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Notes",
            schema: "shop",
            table: "Customer");

        migrationBuilder.AlterTable(
            name: "Customer",
            schema: "shop",
            oldComment: "Shop customers");
    }
}
