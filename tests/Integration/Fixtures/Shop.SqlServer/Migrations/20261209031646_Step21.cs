using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261209031646_Step21 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterSequence(
            name: "OrderNumbers",
            schema: "billing",
            incrementBy: 5);

        migrationBuilder.RestartSequence(
            name: "OrderNumbers",
            schema: "billing",
            startValue: 5000L);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterSequence(
            name: "OrderNumbers",
            schema: "billing",
            oldIncrementBy: 5);

        migrationBuilder.RestartSequence(
            name: "OrderNumbers",
            schema: "billing",
            startValue: 1000L);
    }
}
