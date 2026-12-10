using System.Text.Json;
using MigrationTrimmer.Infrastructure;

namespace MigrationTrimmer.Sql;

/// <summary>What the harness needs to create the user's DbContext.</summary>
internal sealed record HarnessTarget(
    ProjectOutputs Startup,
    string StartupProjectDirectory,
    ProjectOutputs Migrations,
    string? Context,
    IReadOnlyList<string> AppArgs);

/// <summary>
/// Runs MigrationTrimmer.Harness inside the user's startup project, the same way `dotnet ef`
/// runs ef.dll: with the startup project's deps.json and runtimeconfig.json, so the user's own
/// EF Core and provider assemblies generate the SQL.
/// </summary>
internal static class HarnessRunner
{
    private const string HarnessFileName = "MigrationTrimmer.Harness.dll";

    public static string LocateHarness()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "harness", HarnessFileName);
        if (!File.Exists(path))
        {
            throw TrimmerException.Precondition($"The SQL harness is missing: '{path}'. Reinstall the tool.");
        }

        return path;
    }

    public static async Task<SqlSnapshot> GenerateAsync(
        HarnessTarget target, IProgress<(int Done, int Total)>? progress, CancellationToken cancellationToken)
    {
        var harness = LocateHarness();
        var outputDirectory = Path.Combine(Paths.TempDirectory, "ef-trim-sql-" + Guid.NewGuid().ToString("N"));
        try
        {
            var arguments = new List<string> { "exec" };
            if (target.Startup.DepsFilePath is { } deps && File.Exists(deps))
            {
                arguments.AddRange(["--depsfile", deps]);
            }

            // A class-library startup project has no runtimeconfig.json; fall back to the harness's own.
            var runtimeConfig = target.Startup.RuntimeConfigPath is { } rc && File.Exists(rc)
                ? rc
                : Path.ChangeExtension(harness, ".runtimeconfig.json");
            arguments.AddRange(["--runtimeconfig", runtimeConfig]);

            if (target.Startup.NuGetPackageRoot is { } packageRoot)
            {
                arguments.AddRange(["--additionalprobingpath", packageRoot.TrimEnd('/', '\\')]);
            }

            arguments.Add(harness);
            arguments.AddRange(["--startup-assembly", target.Startup.TargetPath]);
            arguments.AddRange(["--migrations-assembly", target.Migrations.TargetPath]);
            arguments.AddRange(["--out", outputDirectory]);
            if (target.Context is not null)
            {
                arguments.AddRange(["--context", target.Context]);
            }

            if (target.AppArgs.Count > 0)
            {
                arguments.Add("--");
                arguments.AddRange(target.AppArgs);
            }

            var running = ProcessRunner.RunAsync("dotnet", arguments, target.StartupProjectDirectory, cancellationToken);
            if (progress is not null)
            {
                // Cancellation reaches the process through its own token; the wait here never throws.
                var progressFile = Path.Combine(outputDirectory, "progress");
                while (await Task.WhenAny(running, Task.Delay(200, CancellationToken.None)).ConfigureAwait(false) != running)
                {
                    if (ReadProgress(progressFile) is { } value)
                    {
                        progress.Report(value);
                    }
                }
            }

            var result = await running.ConfigureAwait(false);
            if (!result.Succeeded)
            {
                throw TrimmerException.Precondition(
                    "Could not generate migration SQL. EF Core could not create the DbContext the way `dotnet ef` does; " +
                    "check that the startup project references Microsoft.EntityFrameworkCore.Design and that " +
                    "`dotnet ef migrations script` works.\n" + result.CombinedOutput.Trim());
            }

            return Read(outputDirectory);
        }
        finally
        {
            if (Directory.Exists(outputDirectory))
            {
                Directory.Delete(outputDirectory, recursive: true);
            }
        }
    }

    private static (int Done, int Total)? ReadProgress(string file)
    {
        try
        {
            var parts = File.Exists(file) ? File.ReadAllText(file).Split(' ') : [];
            return parts.Length == 2
                   && int.TryParse(parts[0], System.Globalization.CultureInfo.InvariantCulture, out var done)
                   && int.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out var total)
                ? (done, total)
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null; // replaced while being read: the next poll gets it
        }
    }

    internal static SqlSnapshot Read(string outputDirectory)
    {
        var index = JsonSerializer.Deserialize(
                        File.ReadAllText(Path.Combine(outputDirectory, "migrations.json")),
                        TrimmerJson.Default.HarnessIndex)
                    ?? throw TrimmerException.Precondition("The SQL harness wrote no migration list.");

        var migrations = index.Migrations
            .Select(id => new MigrationScripts(
                id,
                ReadOutcome(outputDirectory, id, "up"),
                ReadOutcome(outputDirectory, id, "down"),
                ReadOutcome(outputDirectory, id, "up.idempotent"),
                ReadOutcome(outputDirectory, id, "down.idempotent")))
            .ToList();
        var tables = (index.Tables ?? [])
            .ToDictionary(t => t.Id, t => new MigrationTables(t.Up, t.Down, t.UpUses, t.DownUses, t.UsesError), StringComparer.Ordinal);
        return new SqlSnapshot(index.Context, migrations, tables);
    }

    private static ScriptOutcome ReadOutcome(string directory, string id, string direction)
    {
        var sql = Path.Combine(directory, $"{id}.{direction}.sql");
        if (File.Exists(sql))
        {
            return new ScriptOutcome(File.ReadAllBytes(sql), null); // compared as raw bytes
        }

        var error = Path.Combine(directory, $"{id}.{direction}.error");
        return ScriptOutcome.FromError(File.Exists(error) ? File.ReadAllText(error) : "no output");
    }
}

internal sealed record HarnessIndex(string Context, IReadOnlyList<string> Migrations, IReadOnlyList<HarnessTables>? Tables);

internal sealed record HarnessTables(
    string Id,
    IReadOnlyList<string>? Up,
    IReadOnlyList<string>? Down,
    IReadOnlyList<TableUse>? UpUses = null,
    IReadOnlyList<TableUse>? DownUses = null,
    string? UsesError = null);
