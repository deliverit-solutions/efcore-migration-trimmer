using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Shop.Npgsql.Migrations;

/// <inheritdoc />
public partial class _20261208233010_Step14 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Shipment",
            schema: "shop",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                OrderId = table.Column<int>(type: "integer", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Shipment", x => x.Id);
                table.ForeignKey(
                    name: "FK_Shipment_Order_OrderId",
                    column: x => x.OrderId,
                    principalSchema: "shop",
                    principalTable: "Order",
                    principalColumn: "Id");
            });

        migrationBuilder.CreateTable(
            name: "CourierShipment",
            schema: "shop",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false),
                Courier = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CourierShipment", x => x.Id);
                table.ForeignKey(
                    name: "FK_CourierShipment_Shipment_Id",
                    column: x => x.Id,
                    principalSchema: "shop",
                    principalTable: "Shipment",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "PickupShipment",
            schema: "shop",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false),
                PickupPoint = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PickupShipment", x => x.Id);
                table.ForeignKey(
                    name: "FK_PickupShipment_Shipment_Id",
                    column: x => x.Id,
                    principalSchema: "shop",
                    principalTable: "Shipment",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.InsertData(
            schema: "shop",
            table: "Shipment",
            columns: new[] { "Id", "OrderId" },
            values: new object[,]
            {
                { 1, null },
                { 2, null }
            });

        migrationBuilder.InsertData(
            schema: "shop",
            table: "CourierShipment",
            columns: new[] { "Id", "Courier" },
            values: new object[] { 1, "Rapid" });

        migrationBuilder.InsertData(
            schema: "shop",
            table: "PickupShipment",
            columns: new[] { "Id", "PickupPoint" },
            values: new object[] { 2, "Corner kiosk" });

        migrationBuilder.CreateIndex(
            name: "IX_Shipment_OrderId",
            schema: "shop",
            table: "Shipment",
            column: "OrderId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "CourierShipment",
            schema: "shop");

        migrationBuilder.DropTable(
            name: "PickupShipment",
            schema: "shop");

        migrationBuilder.DropTable(
            name: "Shipment",
            schema: "shop");
    }
}
