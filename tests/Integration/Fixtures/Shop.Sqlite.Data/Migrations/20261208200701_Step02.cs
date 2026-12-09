using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.Sqlite.Data.Migrations;

/// <inheritdoc />
public partial class _20261208200701_Step02 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "ShippingAddress_City",
            table: "Customer",
            type: "TEXT",
            maxLength: 100,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ShippingAddress_Street",
            table: "Customer",
            type: "TEXT",
            maxLength: 200,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "Order",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                CustomerId = table.Column<int>(type: "INTEGER", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Order", x => x.Id);
                table.ForeignKey(
                    name: "FK_Order_Customer_CustomerId",
                    column: x => x.CustomerId,
                    principalTable: "Customer",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Order_CustomerId",
            table: "Order",
            column: "CustomerId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Order");

        migrationBuilder.DropColumn(
            name: "ShippingAddress_City",
            table: "Customer");

        migrationBuilder.DropColumn(
            name: "ShippingAddress_Street",
            table: "Customer");
    }
}
