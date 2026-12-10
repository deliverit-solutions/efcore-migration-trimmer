using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.Npgsql.Migrations;

/// <inheritdoc />
public partial class _20261209032359_Step22 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.RenameSequence(
            name: "OrderNumbers",
            schema: "billing",
            newName: "OrderNumbers",
            newSchema: "shop");

        migrationBuilder.DropSchema(
            name: "billing");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "billing");

        migrationBuilder.RenameSequence(
            name: "OrderNumbers",
            schema: "shop",
            newName: "OrderNumbers",
            newSchema: "billing");
    }
}
