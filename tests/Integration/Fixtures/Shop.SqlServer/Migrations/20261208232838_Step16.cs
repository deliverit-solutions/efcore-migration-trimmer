using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261208232838_Step16 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.UpdateData(
            schema: "shop",
            table: "CourierShipment",
            keyColumn: "Id",
            keyValue: 1,
            column: "Courier",
            value: "Swift");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.UpdateData(
            schema: "shop",
            table: "CourierShipment",
            keyColumn: "Id",
            keyValue: 1,
            column: "Courier",
            value: "Rapid");
    }
}
