using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.Npgsql.Migrations;

/// <inheritdoc />
public partial class _20261209102930_Step37 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateSequence(
            name: "WarehouseHiLo",
            schema: "shop",
            incrementBy: 10);

        migrationBuilder.CreateTable(
            name: "Warehouse",
            schema: "shop",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false),
                Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Warehouse", x => x.Id);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Warehouse",
            schema: "shop");

        migrationBuilder.DropSequence(
            name: "WarehouseHiLo",
            schema: "shop");
    }
}
