using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.Sqlite.Data.Migrations;

/// <inheritdoc />
public partial class _20261209090738_Step34 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Supplier",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false),
                Name = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Supplier", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "SupplierContact",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false),
                Phone = table.Column<string>(type: "TEXT", maxLength: 30, nullable: true),
                Email = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SupplierContact", x => x.Id);
                table.ForeignKey(
                    name: "FK_SupplierContact_Supplier_Id",
                    column: x => x.Id,
                    principalTable: "Supplier",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "SupplierContact");

        migrationBuilder.DropTable(
            name: "Supplier");
    }
}
