// SQL-generation harness for efcore-migration-trimmer.
//
// Started by the tool as:
//   dotnet exec --depsfile <startup>.deps.json --runtimeconfig <startup>.runtimeconfig.json
//               [--additionalprobingpath <nuget root>] MigrationTrimmer.Harness.dll
//               --startup-assembly <path> --migrations-assembly <path> --out <dir>
//               [--context <name>] [-- <app args>]
//
// It creates the DbContext the same way `dotnet ef` does (DbContextActivator: design-time
// factory, application host or parameterless constructor), then asks EF Core's own IMigrator
// for the up and down script of every migration. It never opens a database connection.
//
// Output in <dir>:
//   migrations.json                    context type, migration ids (oldest first), the
//                                      tables each migration's Up()/Down() operations name,
//                                      and the columns, data and principals of each use
//   <id>.<direction>.sql               generated script; direction is up, down,
//                                      up.idempotent or down.idempotent
//   <id>.<direction>.error             exception text, when generation throws
//   progress                           "<done> <total>" migrations, replaced after each one
//                                      (the tool reads it to show progress)
//
// GenerateScript always generates in script mode (SQL Server output contains GO batch
// separators), the same scripts `dotnet ef migrations script [--idempotent]` writes
// (dotnet/efcore release/11.0, src/EFCore.Relational/Migrations/Internal/Migrator.cs,
// Migrator.GenerateScript adds MigrationsSqlGenerationOptions.Script).
//
// Exit codes: 0 done (per-migration errors are in files), 10 fatal (bad arguments,
// context not found or not creatable).

using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationTrimmer.Harness;

internal static class Program
{
    private const int Fatal = 10;
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static int Main(string[] args)
    {
        try
        {
            var options = HarnessOptions.Parse(args);
            return Run(options);
        }
        catch (HarnessException ex)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            return Fatal;
        }
#pragma warning disable CA1031 // Report any failure to the tool instead of crashing with a stack dump.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Console.Error.WriteLine($"error: {ex}");
            return Fatal;
        }
    }

    private static int Run(HarnessOptions options)
    {
        EF.IsDesignTime = true;

        var startupAssembly = LoadAssembly(options.StartupAssemblyPath);
        var migrationsAssembly = LoadAssembly(options.MigrationsAssemblyPath);
        var contextType = FindContextType(migrationsAssembly, options.ContextName);

        var reporter = new OperationReportHandler(
            errorHandler: m => Console.Error.WriteLine($"error: {m}"),
            warningHandler: m => Console.Error.WriteLine($"warn: {m}"),
            informationHandler: _ => { },
            verboseHandler: _ => { });

        using var context = DbContextActivator.CreateInstance(contextType, startupAssembly, reporter, options.AppArgs);

        var efMigrations = context.GetService<IMigrationsAssembly>();
        if (!string.Equals(efMigrations.Assembly.GetName().Name, migrationsAssembly.GetName().Name, StringComparison.Ordinal))
        {
            throw new HarnessException(
                $"The context uses migrations from '{efMigrations.Assembly.GetName().Name}', " +
                $"but --project points to '{migrationsAssembly.GetName().Name}'.");
        }

        // Sorted by id, as EF applies them: MigrationsAssembly.Migrations is a SortedList keyed by id
        // (dotnet/efcore release/11.0, src/EFCore.Relational/Migrations/Internal/MigrationsAssembly.cs).
        var ids = efMigrations.Migrations.Keys.ToList();
        var migrator = context.GetService<IMigrator>();

        Directory.CreateDirectory(options.OutputDirectory);
        for (var i = 0; i < ids.Count; i++)
        {
            var previous = i == 0 ? Migration.InitialDatabase : ids[i - 1];
            var path = Path.Combine(options.OutputDirectory, ids[i]);
            Generate(migrator, previous, ids[i], MigrationsSqlGenerationOptions.Default, path + ".up");
            Generate(migrator, ids[i], previous, MigrationsSqlGenerationOptions.Default, path + ".down");
            Generate(migrator, previous, ids[i], MigrationsSqlGenerationOptions.Idempotent, path + ".up.idempotent");
            Generate(migrator, ids[i], previous, MigrationsSqlGenerationOptions.Idempotent, path + ".down.idempotent");
            WriteProgress(options.OutputDirectory, i + 1, ids.Count);
        }

        var provider = context.Database.ProviderName;
        var tables = efMigrations.Migrations
            .Select(m => TablesOf(efMigrations, m.Key, m.Value, provider))
            .ToList();

        var result = new HarnessResult(contextType.FullName ?? contextType.Name, ids, tables);
        File.WriteAllText(
            Path.Combine(options.OutputDirectory, "migrations.json"),
            JsonSerializer.Serialize(result, HarnessJson.Default.HarnessResult),
            Utf8NoBom);
        return 0;
    }

    // Written beside and moved over the old file, so a reader never sees half a line.
    private static void WriteProgress(string directory, int done, int total)
    {
        var temporary = Path.Combine(directory, "progress.tmp");
        File.WriteAllText(temporary, $"{done} {total}", Utf8NoBom);
        File.Move(temporary, Path.Combine(directory, "progress"), overwrite: true);
    }

    private static void Generate(
        IMigrator migrator, string from, string to, MigrationsSqlGenerationOptions sqlOptions, string pathWithoutExtension)
    {
        string sql;
        try
        {
            sql = migrator.GenerateScript(from, to, sqlOptions);
        }
#pragma warning disable CA1031 // A throwing migration is a result to compare, not a harness failure.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            File.WriteAllText(pathWithoutExtension + ".error", ex.ToString(), Utf8NoBom);
            return;
        }

        File.WriteAllText(pathWithoutExtension + ".sql", sql, Utf8NoBom);
    }

    private static MigrationTables TablesOf(IMigrationsAssembly assembly, string id, TypeInfo type, string? provider)
    {
        try
        {
            var migration = assembly.CreateMigration(type, provider ?? string.Empty);
            var tables = new MigrationTables(
                id, OperationTables.TablesOf(migration.UpOperations), OperationTables.TablesOf(migration.DownOperations));
            try
            {
                var sqlite = string.Equals(provider, OperationTables.SqliteProvider, StringComparison.Ordinal);
                return tables with
                {
                    UpUses = OperationTables.UsesOf(migration.UpOperations, sqlite),
                    DownUses = OperationTables.UsesOf(migration.DownOperations, sqlite),
                };
            }
#pragma warning disable CA1031 // Unknown uses only turn trimming inside entities off for this migration; the tool warns.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                return tables with { UsesError = ex.GetType().Name + ": " + ex.Message };
            }
        }
#pragma warning disable CA1031 // Unknown tables only turn partial trimming off for this migration.
        catch (Exception)
#pragma warning restore CA1031
        {
            return new MigrationTables(id, null, null);
        }
    }

    private static Assembly LoadAssembly(string path)
    {
        // Load by name so the assembly comes from the startup project's deps.json (the
        // default load context), the same copy EF Core itself will resolve.
        var name = AssemblyName.GetAssemblyName(path);
        return Assembly.Load(name);
    }

    private static Type FindContextType(Assembly migrationsAssembly, string? contextName)
    {
        Type[] types;
        try
        {
            types = migrationsAssembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            types = ex.Types.Where(t => t is not null).ToArray()!;
        }

        var contexts = types
            .Where(t => t.GetCustomAttribute<MigrationAttribute>() is not null)
            .Select(t => t.GetCustomAttribute<DbContextAttribute>()?.ContextType)
            .OfType<Type>()
            .Distinct()
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .ToList();

        if (contexts.Count == 0)
        {
            throw new HarnessException($"No migrations found in '{migrationsAssembly.GetName().Name}'.");
        }

        if (contextName is null)
        {
            if (contexts.Count > 1)
            {
                throw new HarnessException(
                    "More than one DbContext has migrations in this project. Use --context. Found: " +
                    string.Join(", ", contexts.Select(c => c.FullName)));
            }

            return contexts[0];
        }

        var matches = contexts
            .Where(c => string.Equals(c.FullName, contextName, StringComparison.Ordinal)
                        || string.Equals(c.Name, contextName, StringComparison.Ordinal))
            .ToList();

        return matches.Count switch
        {
            1 => matches[0],
            0 => throw new HarnessException(
                $"No DbContext named '{contextName}' has migrations in this project. Found: " +
                string.Join(", ", contexts.Select(c => c.FullName))),
            _ => throw new HarnessException(
                $"'{contextName}' is ambiguous; use the full name. Found: " +
                string.Join(", ", matches.Select(c => c.FullName))),
        };
    }
}
