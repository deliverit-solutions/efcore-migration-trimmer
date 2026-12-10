using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261209031622_Step20 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "billing");

        migrationBuilder.AlterDatabase(
            collation: "Latin1_General_100_CI_AS");

        migrationBuilder.CreateSequence<int>(
            name: "OrderNumbers",
            schema: "billing",
            startValue: 1000L);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterDatabase(
            oldCollation: "Latin1_General_100_CI_AS");

        migrationBuilder.DropSequence(
            name: "OrderNumbers",
            schema: "billing");
    }
}
