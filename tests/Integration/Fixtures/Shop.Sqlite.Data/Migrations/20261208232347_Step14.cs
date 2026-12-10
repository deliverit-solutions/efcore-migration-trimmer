using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Shop.Sqlite.Data.Migrations;

/// <inheritdoc />
public partial class _20261208232347_Step14 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Shipment",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false),
                OrderId = table.Column<int>(type: "INTEGER", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Shipment", x => x.Id);
                table.ForeignKey(
                    name: "FK_Shipment_Order_OrderId",
                    column: x => x.OrderId,
                    principalTable: "Order",
                    principalColumn: "Id");
            });

        migrationBuilder.CreateTable(
            name: "CourierShipment",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false),
                Courier = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CourierShipment", x => x.Id);
                table.ForeignKey(
                    name: "FK_CourierShipment_Shipment_Id",
                    column: x => x.Id,
                    principalTable: "Shipment",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "PickupShipment",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false),
                PickupPoint = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PickupShipment", x => x.Id);
                table.ForeignKey(
                    name: "FK_PickupShipment_Shipment_Id",
                    column: x => x.Id,
                    principalTable: "Shipment",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.InsertData(
            table: "Shipment",
            columns: new[] { "Id", "OrderId" },
            values: new object[,]
            {
                { 1, null },
                { 2, null }
            });

        migrationBuilder.InsertData(
            table: "CourierShipment",
            columns: new[] { "Id", "Courier" },
            values: new object[] { 1, "Rapid" });

        migrationBuilder.InsertData(
            table: "PickupShipment",
            columns: new[] { "Id", "PickupPoint" },
            values: new object[] { 2, "Corner kiosk" });

        migrationBuilder.CreateIndex(
            name: "IX_Shipment_OrderId",
            table: "Shipment",
            column: "OrderId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "CourierShipment");

        migrationBuilder.DropTable(
            name: "PickupShipment");

        migrationBuilder.DropTable(
            name: "Shipment");
    }
}
