using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261209091408_Step28 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<DateTime>(
            name: "CreatedAt",
            schema: "shop",
            table: "Order",
            type: "datetime2",
            nullable: false,
            defaultValueSql: "CURRENT_TIMESTAMP",
            oldClrType: typeof(DateTime),
            oldType: "datetime2");

        migrationBuilder.AddColumn<decimal>(
            name: "PriceWithTax",
            schema: "shop",
            table: "Product",
            type: "decimal(18,2)",
            precision: 18,
            scale: 2,
            nullable: false,
            computedColumnSql: "[Price] * 1.23");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "PriceWithTax",
            schema: "shop",
            table: "Product");

        migrationBuilder.AlterColumn<DateTime>(
            name: "CreatedAt",
            schema: "shop",
            table: "Order",
            type: "datetime2",
            nullable: false,
            oldClrType: typeof(DateTime),
            oldType: "datetime2",
            oldDefaultValueSql: "CURRENT_TIMESTAMP");
    }
}
