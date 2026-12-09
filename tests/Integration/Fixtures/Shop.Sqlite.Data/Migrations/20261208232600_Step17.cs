using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.Sqlite.Data.Migrations;

/// <inheritdoc />
public partial class _20261208232600_Step17 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.RenameColumn(
            name: "Email",
            table: "Customer",
            newName: "EmailAddress");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.RenameColumn(
            name: "EmailAddress",
            table: "Customer",
            newName: "Email");
    }
}
