using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261209102912_Step38 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterDatabase(
            collation: "Latin1_General_100_CI_AS",
            oldCollation: "Latin1_General_100_CI_AS")
            .Annotation("SqlServer:MemoryOptimized", true);

        migrationBuilder.AddColumn<int>(
            name: "Status",
            schema: "shop",
            table: "Order",
            type: "int",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.CreateTable(
            name: "AuditEntry",
            schema: "shop",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                Message = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AuditEntry", x => x.Id)
                    .Annotation("SqlServer:Clustered", false);
            })
            .Annotation("SqlServer:MemoryOptimized", true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "AuditEntry",
            schema: "shop")
            .Annotation("SqlServer:MemoryOptimized", true);

        migrationBuilder.DropColumn(
            name: "Status",
            schema: "shop",
            table: "Order");

        migrationBuilder.AlterDatabase(
            collation: "Latin1_General_100_CI_AS",
            oldCollation: "Latin1_General_100_CI_AS")
            .OldAnnotation("SqlServer:MemoryOptimized", true);
    }
}
