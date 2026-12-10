using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.Npgsql.Migrations;

/// <inheritdoc />
public partial class _20261209092043_Step29 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "BillingAddress_City",
            schema: "shop",
            table: "Customer",
            type: "character varying(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "BillingAddress_Street",
            schema: "shop",
            table: "Customer",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "BillingAddress_City",
            schema: "shop",
            table: "Customer");

        migrationBuilder.DropColumn(
            name: "BillingAddress_Street",
            schema: "shop",
            table: "Customer");
    }
}
