using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261208201833_Step09 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterTable(
            name: "Order",
            schema: "shop")
            .Annotation("SqlServer:IsTemporal", true)
            .Annotation("SqlServer:TemporalHistoryTableName", "OrderHistory")
            .Annotation("SqlServer:TemporalHistoryTableSchema", "shop")
            .Annotation("SqlServer:TemporalPeriodEndColumnName", "PeriodEnd")
            .Annotation("SqlServer:TemporalPeriodStartColumnName", "PeriodStart");

        migrationBuilder.AddColumn<DateTime>(
            name: "PeriodEnd",
            schema: "shop",
            table: "Order",
            type: "datetime2",
            nullable: false,
            defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified))
            .Annotation("SqlServer:TemporalIsPeriodEndColumn", true);

        migrationBuilder.AddColumn<DateTime>(
            name: "PeriodStart",
            schema: "shop",
            table: "Order",
            type: "datetime2",
            nullable: false,
            defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified))
            .Annotation("SqlServer:TemporalIsPeriodStartColumn", true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "PeriodEnd",
            schema: "shop",
            table: "Order")
            .Annotation("SqlServer:TemporalIsPeriodEndColumn", true);

        migrationBuilder.DropColumn(
            name: "PeriodStart",
            schema: "shop",
            table: "Order")
            .Annotation("SqlServer:TemporalIsPeriodStartColumn", true);

        migrationBuilder.AlterTable(
            name: "Order",
            schema: "shop")
            .OldAnnotation("SqlServer:IsTemporal", true)
            .OldAnnotation("SqlServer:TemporalHistoryTableName", "OrderHistory")
            .OldAnnotation("SqlServer:TemporalHistoryTableSchema", "shop")
            .OldAnnotation("SqlServer:TemporalPeriodEndColumnName", "PeriodEnd")
            .OldAnnotation("SqlServer:TemporalPeriodStartColumnName", "PeriodStart");
    }
}
