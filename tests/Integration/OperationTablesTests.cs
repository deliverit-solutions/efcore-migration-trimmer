using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MigrationTrimmer.Harness;

namespace MigrationTrimmer.IntegrationTests;

/// <summary>
/// The harness's analysis of typed migration operations. No processes: these live here only
/// because this project already references EF Core Relational.
/// </summary>
public sealed class OperationTablesTests
{
    private static string Describe(IEnumerable<TableUse> uses) => string.Join(
        " | ",
        uses.Select(u => $"{u.Table}:{(u.Columns is null ? "*" : string.Join(",", u.Columns))}{(u.Data ? ":data" : "")}{(u.Principal ? ":principal" : "")}"));

    [Fact]
    public void Column_key_and_index_operations_name_their_columns()
    {
        MigrationOperation[] operations =
        [
            new AlterColumnOperation { Table = "Customer", Name = "Name" },
            new AddColumnOperation { Table = "Customer", Name = "Phone" },
            new DropColumnOperation { Table = "Product", Name = "Legacy" },
            new RenameColumnOperation { Table = "Customer", Name = "Email", NewName = "EmailAddress" },
            new CreateIndexOperation { Table = "Product", Name = "IX_Product_Sku", Columns = ["Sku"] },
            new AddUniqueConstraintOperation { Table = "Tag", Name = "AK_Tag_Name", Columns = ["Name"] },
            new AddForeignKeyOperation { Table = "Order", Name = "FK", Columns = ["CustomerId"], PrincipalTable = "Customer", PrincipalColumns = ["Id"] },
        ];

        Assert.Equal(
            "Customer:Name | Customer:Phone | Product:Legacy | Customer:Email,EmailAddress | Product:Sku | Tag:Name | Order:CustomerId | Customer:Id:principal",
            Describe(OperationTables.UsesOf(operations, sqlite: false)));
    }

    [Fact]
    public void Data_operations_name_their_columns_and_change_rows()
    {
        MigrationOperation[] operations =
        [
            new InsertDataOperation { Table = "Product", Columns = ["Id", "Name"], Values = new object?[,] { { 1, "Pen" } } },
            new UpdateDataOperation { Table = "Product", KeyColumns = ["Id"], KeyValues = new object?[,] { { 1 } }, Columns = ["Price"], Values = new object?[,] { { 2m } } },
            new DeleteDataOperation { Table = "Product", KeyColumns = ["Id"], KeyValues = new object?[,] { { 3 } } },
        ];

        Assert.Equal(
            "Product:Id,Name:data | Product:Id,Price:data | Product:Id:data",
            Describe(OperationTables.UsesOf(operations, sqlite: false)));
    }

    [Fact]
    public void Tables_that_are_created_or_unknown_need_every_column()
    {
        var create = new CreateTableOperation { Name = "Review" };
        create.ForeignKeys.Add(new AddForeignKeyOperation { Table = "Review", Name = "FK", Columns = ["ProductId"], PrincipalTable = "Product" });
        MigrationOperation[] operations =
        [
            create,
            new AlterTableOperation { Name = "Order" },
            new DropTableOperation { Name = "Legacy" },
            new RenameTableOperation { Name = "Review", NewName = "ProductReview" },
        ];

        Assert.Equal(
            "Review:* | Product::principal | Order:* | Legacy: | Review: | ProductReview:",
            Describe(OperationTables.UsesOf(operations, sqlite: false)));
    }

    [Fact]
    public void Operations_without_a_table_add_nothing()
    {
        MigrationOperation[] operations =
        [
            new SqlOperation { Sql = "SELECT 1;" },
            new CreateSequenceOperation { Name = "OrderNumbers", ClrType = typeof(int) },
            new EnsureSchemaOperation { Name = "billing" },
            new AlterDatabaseOperation(),
            new DropIndexOperation { Name = "IX_Without_Table" }, // not an ITableMigrationOperation; Table may be null
            new RenameIndexOperation { Name = "IX_A", NewName = "IX_B" },
        ];

        Assert.Empty(OperationTables.UsesOf(operations, sqlite: false));
        Assert.Equal(
            "Order:",
            Describe(OperationTables.UsesOf([new DropIndexOperation { Name = "IX_Order", Table = "Order" }], sqlite: false)));
    }

    [Fact]
    public void Sqlite_table_rebuilds_need_every_column_but_principals_only_their_key()
    {
        MigrationOperation[] operations =
        [
            new AlterColumnOperation { Table = "Customer", Name = "Name" },
            new AddColumnOperation { Table = "Customer", Name = "Phone" },
            new AddColumnOperation { Table = "Customer", Name = "Notes", Comment = "free text" },
            new RenameIndexOperation { Table = "Product", Name = "IX_A", NewName = "IX_B" },
            new AddCheckConstraintOperation { Table = "Review", Name = "CK", Sql = "1 = 1" },
            new AddForeignKeyOperation { Table = "Order", Name = "FK", Columns = ["CustomerId"], PrincipalTable = "Customer", PrincipalColumns = ["Id"] },
        ];

        Assert.Equal(
            "Customer:* | Customer:Phone | Customer:* | Product:* | Review:* | Order:* | Customer:Id:principal",
            Describe(OperationTables.UsesOf(operations, sqlite: true)));
    }

    [Fact]
    public void Tables_of_operations_include_principals_and_both_rename_names()
    {
        var create = new CreateTableOperation { Name = "Review" };
        create.ForeignKeys.Add(new AddForeignKeyOperation { Table = "Review", Name = "FK", Columns = ["ProductId"], PrincipalTable = "Product" });
        MigrationOperation[] operations =
        [
            create,
            new RenameTableOperation { Name = "Tag", NewName = "Label" },
            new AlterColumnOperation { Table = "Customer", Name = "Name" },
            new SqlOperation { Sql = "SELECT 1;" },
        ];

        Assert.Equal(["Customer", "Label", "Product", "Review", "Tag"], OperationTables.TablesOf(operations));
    }
}
