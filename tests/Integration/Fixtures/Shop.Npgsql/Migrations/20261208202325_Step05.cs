using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Shop.Npgsql.Migrations;

/// <inheritdoc />
public partial class _20261208202325_Step05 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Payment",
            schema: "shop",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                OrderId = table.Column<int>(type: "integer", nullable: false),
                Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                Kind = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                Last4 = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: true),
                Iban = table.Column<string>(type: "character varying(34)", maxLength: 34, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Payment", x => x.Id);
                table.ForeignKey(
                    name: "FK_Payment_Order_OrderId",
                    column: x => x.OrderId,
                    principalSchema: "shop",
                    principalTable: "Order",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Payment_OrderId",
            schema: "shop",
            table: "Payment",
            column: "OrderId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Payment",
            schema: "shop");
    }
}
