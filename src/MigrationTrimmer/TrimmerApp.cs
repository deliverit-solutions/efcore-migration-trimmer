using System.CommandLine;
using System.Globalization;
using MigrationTrimmer.Commands;
using MigrationTrimmer.Infrastructure;
using MigrationTrimmer.Sql;

namespace MigrationTrimmer;

/// <summary>Command-line entry point: `dotnet ef-trim trim | verify | restore`.</summary>
internal static class TrimmerApp
{
    public static async Task<int> RunAsync(string[] args, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        // Everything after `--` goes to the application, as with `dotnet ef`.
        var separator = Array.IndexOf(args, "--");
        var toolArgs = separator < 0 ? args : args[..separator];
        var appArgs = separator < 0 ? [] : args[(separator + 1)..];

        var root = BuildCommands(output, error, appArgs);
        var parseResult = root.Parse(toolArgs);
        if (parseResult.Errors.Count > 0)
        {
            foreach (var parseError in parseResult.Errors)
            {
                error.WriteLine($"error: {parseError.Message}");
            }

            error.WriteLine("Run 'dotnet ef-trim --help' for usage.");
            return ExitCodes.UsageOrPrecondition;
        }

        var configuration = new InvocationConfiguration { Output = output, Error = error, EnableDefaultExceptionHandler = false };
        return await parseResult.InvokeAsync(configuration, cancellationToken).ConfigureAwait(false);
    }

    private static RootCommand BuildCommands(TextWriter output, TextWriter error, string[] appArgs)
    {
        var project = new Option<string>("--project", "-p")
        {
            Description = "The project that contains the migrations (folder or .csproj).",
            Required = true,
        };
        var startupProject = new Option<string?>("--startup-project", "-s")
        {
            Description = "The project EF Core uses to create the DbContext. Defaults to --project.",
        };
        var context = new Option<string?>("--context", "-c")
        {
            Description = "The DbContext to use, when the project has migrations for more than one.",
        };
        var configuration = new Option<string>("--configuration")
        {
            Description = "Build configuration.",
            DefaultValueFactory = _ => "Debug",
        };
        var framework = new Option<string?>("--framework")
        {
            Description = "Target framework, when the startup project targets several.",
        };
        var mainBranch = new Option<string?>("--main-branch")
        {
            Description = "Branch whose history must contain the full Designer files. Defaults to origin/HEAD, main or master.",
        };

        var buildArgs = new Option<string[]>("--build-arg")
        {
            Description = "Extra argument for `dotnet build`, e.g. --build-arg=-p:Flag=true. Can be repeated.",
        };

        ProjectOptions ReadProjectOptions(ParseResult result) => new(
            result.GetRequiredValue(project),
            result.GetValue(startupProject),
            result.GetValue(context),
            new BuildSettings(result.GetRequiredValue(configuration), result.GetValue(framework), result.GetValue(buildArgs) ?? []),
            appArgs,
            result.GetValue(mainBranch));

        // trim
        var keepLast = new Option<int>("--keep-last")
        {
            Description = $"How many of the newest Designer files to leave untouched (minimum {TrimCommand.MinimumKeepLast}).",
            DefaultValueFactory = _ => 3,
        };
        var exclude = new Option<string[]>("--exclude")
        {
            Description = "Migrations never to trim (id, name or timestamp). Can be repeated.",
            AllowMultipleArgumentsPerToken = true,
        };
        var dryRun = new Option<bool>("--dry-run")
        {
            Description = "Run the full analysis and report, but do not change any file.",
        };

        var noPartial = new Option<bool>("--no-partial")
        {
            Description = "Trim whole files only; do not try to keep just the entities a kept file needs.",
        };

        var trim = new Command("trim", "Trim old Designer files without changing the SQL any migration generates.")
        {
            project, startupProject, context, configuration, framework, buildArgs, mainBranch, keepLast, exclude, dryRun, noPartial,
        };
        trim.SetAction((result, token) => RunCommandAsync(error, async () =>
        {
            var options = new TrimOptions(
                ReadProjectOptions(result),
                result.GetValue(keepLast),
                result.GetValue(exclude) ?? [],
                result.GetValue(dryRun),
                Partial: !result.GetValue(noPartial));
            var report = await TrimCommand.RunAsync(options, output, token).ConfigureAwait(false);
            WriteTrimReport(output, report);
            return ExitCodes.Success;
        }));

        // verify
        var verify = new Command("verify", "Check that trimmed and full Designer files generate identical SQL. Never modifies files.")
        {
            project, startupProject, context, configuration, framework, buildArgs, mainBranch,
        };
        verify.SetAction((result, token) => RunCommandAsync(error, async () =>
        {
            var report = await VerifyCommand.RunAsync(ReadProjectOptions(result), output, token).ConfigureAwait(false);
            if (report.FilesChecked == 0)
            {
                return ExitCodes.Success;
            }

            if (report.Differences.Count == 0)
            {
                output.WriteLine(Invariant(
                    $"OK: {report.MigrationsCompared} migrations generate identical SQL with {report.FilesChecked} trimmed Designer files."));
                return ExitCodes.Success;
            }

            error.WriteLine($"SQL differs in {report.Differences.Count} script(s):");
            foreach (var difference in report.Differences)
            {
                error.WriteLine($"  {difference.MigrationId} {Name(difference.Direction)}: {difference.Reason}");
            }

            error.WriteLine("Run 'dotnet ef-trim restore --all' and trim again with the current EF Core version.");
            return ExitCodes.SqlDiffers;
        }));

        // restore
        var migration = new Option<string[]>("--migration", "-m")
        {
            Description = "Migration to restore (id, name or timestamp). Can be repeated.",
            AllowMultipleArgumentsPerToken = true,
        };
        var all = new Option<bool>("--all") { Description = "Restore every trimmed Designer file." };
        var restore = new Command("restore", "Bring back full Designer files from git history.")
        {
            project, migration, all,
        };
        restore.SetAction((result, token) => RunCommandAsync(error, async () =>
        {
            var restored = await RestoreCommand.RunAsync(
                    new RestoreOptions(result.GetRequiredValue(project), result.GetValue(migration) ?? [], result.GetValue(all)),
                    token)
                .ConfigureAwait(false);
            output.WriteLine(Invariant($"Restored {restored.Count} Designer file(s):"));
            foreach (var path in restored)
            {
                output.WriteLine($"  {path}");
            }

            return ExitCodes.Success;
        }));

        return new RootCommand("Shrinks old EF Core migration Designer files without changing the SQL any migration generates.")
        {
            trim, verify, restore,
        };
    }

    private static async Task<int> RunCommandAsync(TextWriter error, Func<Task<int>> command)
    {
        try
        {
            return await command().ConfigureAwait(false);
        }
        catch (TrimmerException ex)
        {
            await error.WriteLineAsync($"error: {ex.Message}").ConfigureAwait(false);
            return ex.ExitCode;
        }
        catch (OperationCanceledException)
        {
            await error.WriteLineAsync("Cancelled. The working tree was not changed.").ConfigureAwait(false);
            return ExitCodes.UsageOrPrecondition;
        }
#pragma warning disable CA1031 // Keep the documented exit codes (0-3) even for unexpected failures.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            await error.WriteLineAsync($"error: unexpected failure: {ex}").ConfigureAwait(false);
            return ExitCodes.UsageOrPrecondition;
        }
    }

    private static void WriteTrimReport(TextWriter output, TrimReport report)
    {
        output.WriteLine();
        var lines = report.Trimmed.Sum(t => t.LinesRemoved);
        var bytes = report.Trimmed.Sum(t => t.BytesRemoved);
        var verb = report.DryRun ? "Would trim" : "Trimmed";
        output.WriteLine(Invariant($"{verb} {report.Trimmed.Count} Designer file(s): {lines:N0} lines, {bytes:N0} bytes removed."));
        foreach (var file in report.Trimmed)
        {
            var kept = new List<string>();
            if (file.KeptEntities is { Count: > 0 } entities)
            {
                kept.Add("keeps " + string.Join(", ", entities));
            }

            if (file.KeyOnlyEntities is { Count: > 0 } keys)
            {
                kept.Add("keys only: " + string.Join(", ", keys));
            }

            output.WriteLine(file.KeptEntities is not null
                ? Invariant($"  {file.MigrationId}  -{file.LinesRemoved} lines (partial: {string.Join("; ", kept)})")
                : Invariant($"  {file.MigrationId}  -{file.LinesRemoved} lines"));
        }

        if (report.Kept.Count > 0)
        {
            output.WriteLine(Invariant($"Kept {report.Kept.Count}:"));
            foreach (var kept in report.Kept)
            {
                output.WriteLine($"  {kept.MigrationId}  {kept.Reason}");
            }
        }

        foreach (var warning in report.Warnings)
        {
            output.WriteLine($"warning: {warning}");
        }

        if (report.ManifestPath is not null)
        {
            output.WriteLine($"Manifest: {report.ManifestPath}. Commit it together with the trimmed files.");
        }
        else if (report.DryRun)
        {
            output.WriteLine("Dry run: no files were changed.");
        }
    }

    private static string Name(Direction direction) => direction == Direction.Up ? "up" : "down";

    private static string Invariant(FormattableString value) => value.ToString(CultureInfo.InvariantCulture);
}
