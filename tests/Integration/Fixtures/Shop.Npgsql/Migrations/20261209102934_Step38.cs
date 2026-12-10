using Microsoft.EntityFrameworkCore.Migrations;
using Shop;

#nullable disable

namespace Shop.Npgsql.Migrations;

/// <inheritdoc />
public partial class _20261209102934_Step38 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterDatabase()
            .Annotation("Npgsql:Enum:order_status", "new,paid,shipped")
            .Annotation("Npgsql:PostgresExtension:citext", ",,")
            .OldAnnotation("Npgsql:PostgresExtension:citext", ",,");

        migrationBuilder.AddColumn<OrderStatus>(
            name: "Status",
            schema: "shop",
            table: "Order",
            type: "order_status",
            nullable: false,
            defaultValue: OrderStatus.New);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Status",
            schema: "shop",
            table: "Order");

        migrationBuilder.AlterDatabase()
            .Annotation("Npgsql:PostgresExtension:citext", ",,")
            .OldAnnotation("Npgsql:Enum:order_status", "new,paid,shipped")
            .OldAnnotation("Npgsql:PostgresExtension:citext", ",,");
    }
}
