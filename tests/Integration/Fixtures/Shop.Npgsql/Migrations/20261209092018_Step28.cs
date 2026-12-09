using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.Npgsql.Migrations;

/// <inheritdoc />
public partial class _20261209092018_Step28 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<DateTime>(
            name: "CreatedAt",
            schema: "shop",
            table: "Order",
            type: "timestamp with time zone",
            nullable: false,
            defaultValueSql: "CURRENT_TIMESTAMP",
            oldClrType: typeof(DateTime),
            oldType: "timestamp with time zone");

        migrationBuilder.AddColumn<decimal>(
            name: "PriceWithTax",
            schema: "shop",
            table: "Product",
            type: "numeric(18,2)",
            precision: 18,
            scale: 2,
            nullable: false,
            computedColumnSql: "\"Price\" * 1.23",
            stored: true);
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
            type: "timestamp with time zone",
            nullable: false,
            oldClrType: typeof(DateTime),
            oldType: "timestamp with time zone",
            oldDefaultValueSql: "CURRENT_TIMESTAMP");
    }
}
