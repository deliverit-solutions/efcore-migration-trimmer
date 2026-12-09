using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Shop.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261209091725_Step36 : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropPrimaryKey(
            name: "PK_Tag",
            schema: "shop",
            table: "Tag");

        migrationBuilder.DropIndex(
            name: "IX_Order_CustomerId",
            schema: "shop",
            table: "Order");

        migrationBuilder.DropIndex(
            name: "IX_Customer_Name",
            schema: "shop",
            table: "Customer");

        migrationBuilder.AlterColumn<string>(
            name: "Notes",
            schema: "shop",
            table: "Customer",
            type: "nvarchar(400)",
            maxLength: 400,
            nullable: true,
            comment: "Free text from the support team",
            oldClrType: typeof(string),
            oldType: "nvarchar(400)",
            oldMaxLength: 400,
            oldNullable: true,
            oldComment: "Free text from the support team")
            .Annotation("SqlServer:Sparse", true);

        migrationBuilder.AddPrimaryKey(
            name: "PK_Tag",
            schema: "shop",
            table: "Tag",
            column: "Id")
            .Annotation("SqlServer:Clustered", false);

        migrationBuilder.CreateIndex(
            name: "IX_Order_CustomerId",
            schema: "shop",
            table: "Order",
            column: "CustomerId")
            .Annotation("SqlServer:Include", new[] { "CreatedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_Customer_Name",
            schema: "shop",
            table: "Customer",
            column: "Name")
            .Annotation("SqlServer:FillFactor", 80);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropPrimaryKey(
            name: "PK_Tag",
            schema: "shop",
            table: "Tag");

        migrationBuilder.DropIndex(
            name: "IX_Order_CustomerId",
            schema: "shop",
            table: "Order");

        migrationBuilder.DropIndex(
            name: "IX_Customer_Name",
            schema: "shop",
            table: "Customer");

        migrationBuilder.AlterColumn<string>(
            name: "Notes",
            schema: "shop",
            table: "Customer",
            type: "nvarchar(400)",
            maxLength: 400,
            nullable: true,
            comment: "Free text from the support team",
            oldClrType: typeof(string),
            oldType: "nvarchar(400)",
            oldMaxLength: 400,
            oldNullable: true,
            oldComment: "Free text from the support team")
            .OldAnnotation("SqlServer:Sparse", true);

        migrationBuilder.AddPrimaryKey(
            name: "PK_Tag",
            schema: "shop",
            table: "Tag",
            column: "Id");

        migrationBuilder.CreateIndex(
            name: "IX_Order_CustomerId",
            schema: "shop",
            table: "Order",
            column: "CustomerId");

        migrationBuilder.CreateIndex(
            name: "IX_Customer_Name",
            schema: "shop",
            table: "Customer",
            column: "Name");
    }
}
