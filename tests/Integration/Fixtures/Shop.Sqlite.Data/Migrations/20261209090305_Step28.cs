using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.Sqlite.Data.Migrations;

/// <inheritdoc />
public partial class _20261209090305_Step28 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<DateTime>(
            name: "CreatedAt",
            table: "Order",
            type: "TEXT",
            nullable: false,
            defaultValueSql: "CURRENT_TIMESTAMP",
            oldClrType: typeof(DateTime),
            oldType: "TEXT");

        migrationBuilder.AddColumn<decimal>(
            name: "PriceWithTax",
            table: "Product",
            type: "TEXT",
            precision: 18,
            scale: 2,
            nullable: false,
            computedColumnSql: "\"Price\" * 1.23");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "PriceWithTax",
            table: "Product");

        migrationBuilder.AlterColumn<DateTime>(
            name: "CreatedAt",
            table: "Order",
            type: "TEXT",
            nullable: false,
            oldClrType: typeof(DateTime),
            oldType: "TEXT",
            oldDefaultValueSql: "CURRENT_TIMESTAMP");
    }
}
