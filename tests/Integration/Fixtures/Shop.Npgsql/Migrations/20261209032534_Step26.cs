using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.Npgsql.Migrations;

/// <inheritdoc />
public partial class _20261209032534_Step26 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Description",
            schema: "shop",
            table: "Product",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.UpdateData(
            schema: "shop",
            table: "Product",
            keyColumn: "Id",
            keyValue: 1,
            column: "Description",
            value: null);

        migrationBuilder.UpdateData(
            schema: "shop",
            table: "Product",
            keyColumn: "Id",
            keyValue: 2,
            column: "Description",
            value: null);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Description",
            schema: "shop",
            table: "Product");
    }
}
