using System.Text.Json.Serialization;

namespace MigrationTrimmer.Harness;

internal sealed class HarnessException(string message) : Exception(message);

internal sealed record HarnessOptions(
    string StartupAssemblyPath,
    string MigrationsAssemblyPath,
    string OutputDirectory,
    string? ContextName,
    string[] AppArgs)
{
    public static HarnessOptions Parse(string[] args)
    {
        string? startup = null, migrations = null, output = null, context = null;
        var appArgs = Array.Empty<string>();

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--":
                    appArgs = args[(i + 1)..];
                    i = args.Length;
                    break;
                case "--startup-assembly":
                    startup = Value(args, ref i);
                    break;
                case "--migrations-assembly":
                    migrations = Value(args, ref i);
                    break;
                case "--out":
                    output = Value(args, ref i);
                    break;
                case "--context":
                    context = Value(args, ref i);
                    break;
                default:
                    throw new HarnessException($"Unknown argument '{args[i]}'.");
            }
        }

        return new HarnessOptions(
            startup ?? throw new HarnessException("--startup-assembly is required."),
            migrations ?? startup,
            output ?? throw new HarnessException("--out is required."),
            context,
            appArgs);
    }

    private static string Value(string[] args, ref int i)
    {
        if (i + 1 >= args.Length)
        {
            throw new HarnessException($"{args[i]} needs a value.");
        }

        return args[++i];
    }
}

internal sealed record HarnessResult(string Context, IReadOnlyList<string> Migrations, IReadOnlyList<MigrationTables> Tables);

/// <summary>
/// Tables named by the operations of a migration's Up() and Down(); null when building the
/// operations threw. The uses say how each operation uses each table; null, with the reason in
/// <see cref="UsesError"/>, when listing them threw.
/// </summary>
internal sealed record MigrationTables(
    string Id,
    IReadOnlyList<string>? Up,
    IReadOnlyList<string>? Down,
    IReadOnlyList<TableUse>? UpUses = null,
    IReadOnlyList<TableUse>? DownUses = null,
    string? UsesError = null);

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(HarnessResult))]
internal sealed partial class HarnessJson : JsonSerializerContext;
