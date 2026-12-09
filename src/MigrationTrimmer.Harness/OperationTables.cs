using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationTrimmer.Harness;

/// <summary>
/// How a migration's typed operations use tables. A file of its own so the tests can compile
/// it: the test projects do not reference the harness.
/// </summary>
internal static class OperationTables
{
    internal const string SqliteProvider = "Microsoft.EntityFrameworkCore.Sqlite";

    /// <summary>
    /// Operations SQLite runs by rebuilding the whole table, whose script then lists every column
    /// of the table from the model: dotnet/efcore release/11.0,
    /// src/EFCore.Sqlite.Core/Migrations/SqliteMigrationsSqlGenerator.cs,
    /// SqliteMigrationsSqlGenerator.RewriteOperations.
    /// </summary>
    private static readonly HashSet<Type> SqliteRebuildOperations =
    [
        typeof(AddPrimaryKeyOperation), typeof(AddUniqueConstraintOperation), typeof(AddCheckConstraintOperation),
        typeof(AlterTableOperation), typeof(DropCheckConstraintOperation), typeof(DropForeignKeyOperation),
        typeof(DropPrimaryKeyOperation), typeof(DropUniqueConstraintOperation), typeof(DropColumnOperation),
        typeof(AddForeignKeyOperation), typeof(AlterColumnOperation),
    ];

    /// <summary>
    /// How each operation uses each table: the columns it names (null: every column), whether it
    /// changes data, and whether it names the table only as a foreign-key principal. Table
    /// operations it does not know need every column of their table; operations without a table
    /// (Sql, sequences, schemas, provider-specific ones) add nothing. Property names from dotnet/efcore
    /// release/11.0, src/EFCore.Relational/Migrations/Operations/ (ColumnOperation,
    /// DropColumnOperation, RenameColumnOperation, CreateIndexOperation, AddPrimaryKeyOperation,
    /// AddUniqueConstraintOperation, AddForeignKeyOperation, InsertDataOperation,
    /// UpdateDataOperation, DeleteDataOperation, CreateTableOperation, RenameTableOperation).
    /// </summary>
    internal static IReadOnlyList<TableUse> UsesOf(IEnumerable<MigrationOperation> operations, bool sqlite)
    {
        var uses = new List<TableUse>();
        foreach (var operation in operations)
        {
            var count = uses.Count;
            switch (operation)
            {
                case CreateTableOperation create:
                    uses.Add(new TableUse(create.Name, null));
                    uses.AddRange(create.ForeignKeys.Select(Principal));
                    break;
                case DropTableOperation drop:
                    uses.Add(new TableUse(drop.Name, []));
                    break;
                case RenameTableOperation rename:
                    uses.Add(new TableUse(rename.Name, []));
                    if (rename.NewName is not null)
                    {
                        uses.Add(new TableUse(rename.NewName, []));
                    }

                    break;
                case RenameColumnOperation rename:
                    uses.Add(new TableUse(rename.Table, [rename.Name, rename.NewName]));
                    break;
                case ColumnOperation column:
                    uses.Add(new TableUse(column.Table, [column.Name]));
                    break;
                case DropColumnOperation drop:
                    uses.Add(new TableUse(drop.Table, [drop.Name]));
                    break;
                case CreateIndexOperation index:
                    uses.Add(new TableUse(index.Table, index.Columns));
                    break;
                case AddPrimaryKeyOperation key:
                    uses.Add(new TableUse(key.Table, key.Columns));
                    break;
                case AddUniqueConstraintOperation key:
                    uses.Add(new TableUse(key.Table, key.Columns));
                    break;
                case AddForeignKeyOperation foreignKey:
                    uses.Add(new TableUse(foreignKey.Table, foreignKey.Columns));
                    uses.Add(Principal(foreignKey));
                    break;
                case InsertDataOperation insert:
                    uses.Add(new TableUse(insert.Table, insert.Columns, Data: true));
                    break;
                case UpdateDataOperation update:
                    uses.Add(new TableUse(update.Table, [.. update.KeyColumns, .. update.Columns], Data: true));
                    break;
                case DeleteDataOperation delete:
                    uses.Add(new TableUse(delete.Table, delete.KeyColumns, Data: true));
                    break;
                case DropIndexOperation { Table: { } table }: // not an ITableMigrationOperation; Table may be null
                    uses.Add(new TableUse(table, []));
                    break;
                case RenameIndexOperation { Table: { } table }: // the same
                    uses.Add(new TableUse(table, []));
                    break;
                case DropPrimaryKeyOperation or DropUniqueConstraintOperation or DropForeignKeyOperation
                    or AddCheckConstraintOperation or DropCheckConstraintOperation:
                    uses.Add(new TableUse(((ITableMigrationOperation)operation).Table, []));
                    break;
                case ITableMigrationOperation table:
                    uses.Add(new TableUse(table.Table, null));
                    break;
            }

            if (sqlite && NeedsWholeTableOnSqlite(operation))
            {
                for (var i = count; i < uses.Count; i++)
                {
                    if (!uses[i].Principal)
                    {
                        uses[i] = uses[i] with { Columns = null };
                    }
                }
            }
        }

        return uses;

        static TableUse Principal(AddForeignKeyOperation foreignKey) =>
            new(foreignKey.PrincipalTable, foreignKey.PrincipalColumns ?? [], Principal: true);
    }

    /// <summary>
    /// Table names, without schema, of the operations that work on a table. Operations that name
    /// no table (Sql, sequences, schemas, AlterDatabase) add nothing. Types from dotnet/efcore
    /// release/11.0, src/EFCore.Relational/Migrations/Operations/: ITableMigrationOperation.cs
    /// (implemented by DropTableOperation, column, index, key and data operations),
    /// CreateTableOperation.cs, RenameTableOperation.cs and AddForeignKeyOperation.cs.
    /// </summary>
    internal static IReadOnlyList<string> TablesOf(IEnumerable<MigrationOperation> operations)
    {
        var tables = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var operation in operations)
        {
            switch (operation)
            {
                case CreateTableOperation create:
                    tables.Add(create.Name);
                    foreach (var foreignKey in create.ForeignKeys)
                    {
                        tables.Add(foreignKey.PrincipalTable);
                    }

                    break;
                case RenameTableOperation rename:
                    tables.Add(rename.Name);
                    if (rename.NewName is not null)
                    {
                        tables.Add(rename.NewName);
                    }

                    break;
                case AddForeignKeyOperation foreignKey:
                    tables.Add(foreignKey.Table);
                    tables.Add(foreignKey.PrincipalTable);
                    break;
                case ITableMigrationOperation table:
                    tables.Add(table.Table);
                    break;
            }
        }

        return tables.ToList();
    }

    /// <summary>
    /// Operations SQLite turns into a table rebuild, or into a new index built from the model.
    /// From SqliteMigrationsSqlGenerator.RewriteOperations (dotnet/efcore release/11.0,
    /// src/EFCore.Sqlite.Core/Migrations/SqliteMigrationsSqlGenerator.cs): the operation types
    /// in <see cref="SqliteRebuildOperations"/> always rebuild; AddColumn rebuilds when the
    /// column has a comment; RenameIndex is replaced by DropIndex and a CreateIndex taken from
    /// the model's index.
    /// </summary>
    private static bool NeedsWholeTableOnSqlite(MigrationOperation operation) =>
        SqliteRebuildOperations.Contains(operation.GetType())
        || operation is AddColumnOperation { Comment: not null } or RenameIndexOperation;
}

/// <summary>
/// How one operation uses one table: the columns it names (null: every column), whether it
/// changes data, and whether it names the table only as a foreign-key principal.
/// </summary>
internal sealed record TableUse(string Table, IReadOnlyList<string>? Columns, bool Data = false, bool Principal = false);
