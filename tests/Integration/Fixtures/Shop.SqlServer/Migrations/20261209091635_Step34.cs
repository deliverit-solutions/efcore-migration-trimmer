using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261209091635_Step34 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Supplier",
            schema: "shop",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Supplier", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "SupplierContact",
            schema: "shop",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false),
                Phone = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                Email = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SupplierContact", x => x.Id);
                table.ForeignKey(
                    name: "FK_SupplierContact_Supplier_Id",
                    column: x => x.Id,
                    principalSchema: "shop",
                    principalTable: "Supplier",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "SupplierContact",
            schema: "shop");

        migrationBuilder.DropTable(
            name: "Supplier",
            schema: "shop");
    }
}
