using System.Globalization;
using MigrationTrimmer.Commands;

namespace MigrationTrimmer.Reporting;

/// <summary>
/// The end of `trim`: statistics by default; with --verbose first every file, grouped, with
/// what each group means.
/// </summary>
internal static class TrimReportWriter
{
    private const int LabelWidth = 11;

    public static void Write(Reporter reporter, TrimReport report, TimeSpan elapsed)
    {
        foreach (var warning in report.Warnings)
        {
            reporter.Line(reporter.Yellow("warning: ") + warning);
        }

        var names = ShortNames(report.Trimmed);
        if (reporter.Verbose)
        {
            WriteFiles(reporter, report, names);
        }

        var whole = report.Trimmed.Count(t => t.KeptEntities is null);
        var partial = report.Trimmed.Count - whole;
        var skipped = report.MigrationCount - report.Trimmed.Count - report.Kept.Count;
        var lines = report.Trimmed.Sum(t => (long)t.LinesRemoved);
        var bytes = report.Trimmed.Sum(t => t.BytesRemoved);

        reporter.Line();
        reporter.Line(Row(reporter, report.DryRun ? "Would trim" : "Trimmed",
            reporter.Green(Invariant($"{report.Trimmed.Count} of {report.MigrationCount} Designer files")) +
            reporter.Dim(Invariant($" · {whole} whole, {partial} partial"))));
        reporter.Line(Row(reporter, "Removed", Invariant($"{lines:N0} lines") + reporter.Dim(" · " + Size(bytes))));
        reporter.Line(Row(reporter, "Kept", report.Kept.Count == 0
            ? "0"
            : reporter.Yellow(Invariant($"{report.Kept.Count} in full")) + reporter.Dim(" · " + string.Join(", ", report.Kept
                .GroupBy(k => k.Group)
                .OrderByDescending(g => g.Count())
                .ThenBy(g => g.Key)
                .Select(g => Invariant($"{g.Count()} {Label(g.Key, report.MainBranch)}"))))));
        if (skipped > 0)
        {
            reporter.Line(Row(reporter, "Skipped", Invariant($"{skipped}") + reporter.Dim(" · already trimmed, or nothing to remove")));
        }

        if (report.ManifestPath is not null)
        {
            reporter.Line(Row(reporter, "Manifest",
                WorktreeInputs.ForCommandLine(report.ManifestPath) + reporter.Dim(" · commit it with the trimmed files")));
        }
        else if (report.DryRun)
        {
            reporter.Line(Row(reporter, "Dry run", "no files were changed"));
        }

        reporter.Line(Row(reporter, "Done in", Reporter.Duration(elapsed) +
            (reporter.Verbose ? "" : reporter.Dim(" · --verbose lists every file and why"))));
    }

    private static void WriteFiles(Reporter reporter, TrimReport report, Dictionary<string, string> names)
    {
        var width = report.Trimmed.Select(t => t.MigrationId.Length).DefaultIfEmpty(0).Max();
        var whole = report.Trimmed.Where(t => t.KeptEntities is null).ToList();
        var partial = report.Trimmed.Where(t => t.KeptEntities is not null).ToList();

        if (whole.Count > 0)
        {
            reporter.Line();
            reporter.Line(reporter.Bold(Invariant($"Trimmed whole ({whole.Count})")));
            reporter.Line(reporter.Dim("  Every entity is removed; the file keeps its attributes, class and model-level settings."));
            foreach (var file in whole)
            {
                reporter.Line(Invariant($"  {file.MigrationId.PadRight(width)}  -{file.LinesRemoved:N0} lines"));
            }
        }

        if (partial.Count > 0)
        {
            reporter.Line();
            reporter.Line(reporter.Bold(Invariant($"Trimmed partially ({partial.Count})")));
            reporter.Line(reporter.Dim("  Removing every entity changed their SQL, so they keep the entities it reads: the Up() of"));
            reporter.Line(reporter.Dim("  the migration and the Down() of the next one use this model. \"keys only\" entities keep"));
            reporter.Line(reporter.Dim("  just their key, for relationships."));
            foreach (var file in partial)
            {
                var keeps = "keeps " + string.Join(", ", file.KeptEntities!.Select(e => names[e]));
                if (file.KeyOnlyEntities is { Count: > 0 } keys)
                {
                    keeps += "; keys only: " + string.Join(", ", keys.Select(e => names[e]));
                }

                reporter.Line(Invariant($"  {file.MigrationId.PadRight(width)}  -{file.LinesRemoved:N0} lines  ") + reporter.Dim(keeps));
            }
        }

        if (report.Kept.Count > 0)
        {
            reporter.Line();
            reporter.Line(reporter.Bold(Invariant($"Kept in full ({report.Kept.Count})")));
            foreach (var group in report.Kept.GroupBy(k => k.Group).OrderBy(g => g.Key))
            {
                reporter.Line(reporter.Yellow(Invariant($"  {Label(group.Key, report.MainBranch)} ({group.Count()})")));
                reporter.Line(reporter.Dim("    " + Explanation(group.Key, report.MainBranch)));
                foreach (var file in group)
                {
                    reporter.Line($"    {file.MigrationId}  {file.Reason}");
                }
            }
        }
    }

    /// <summary>Entity names without their namespace, unless two entities share a name.</summary>
    internal static Dictionary<string, string> ShortNames(IEnumerable<TrimmedFile> files)
    {
        var all = files
            .SelectMany(f => (f.KeptEntities ?? []).Concat(f.KeyOnlyEntities ?? []))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var ambiguous = all.GroupBy(Short, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
        return all.ToDictionary(name => name, name => ambiguous.Contains(Short(name)) ? name : Short(name), StringComparer.Ordinal);

        static string Short(string name) => name[(name.LastIndexOf('.') + 1)..];
    }

    internal static string Size(long bytes) => bytes switch
    {
        < 1024 => Invariant($"{bytes} B"),
        < 1024 * 1024 => Invariant($"{bytes / 1024.0:0.0} KiB"),
        _ => Invariant($"{bytes / 1024.0 / 1024.0:0.0} MiB"),
    };

    private static string Row(Reporter reporter, string label, string value) => reporter.Bold(label.PadRight(LabelWidth)) + value;

    private static string Label(KeptGroup group, string mainBranch) => group switch
    {
        KeptGroup.SqlDiffers => "needed for SQL",
        KeptGroup.BuildError => "did not compile",
        KeptGroup.Newest => "newest (--keep-last)",
        KeptGroup.Excluded => "excluded (--exclude)",
        KeptGroup.SeveralMigrations => "several migrations in one file",
        KeptGroup.EnvironmentDependent => "environment-dependent",
        KeptGroup.BaselineThrows => "SQL generation throws",
        KeptGroup.NoDesigner => "no Designer file",
        KeptGroup.NothingRemovable => "nothing removable safely",
        KeptGroup.NotOnMainBranch => $"not on {mainBranch} yet",
        KeptGroup.CannotRewrite => "unexpected file shape",
        _ => group.ToString(),
    };

    private static string Explanation(KeptGroup group, string mainBranch) => group switch
    {
        KeptGroup.SqlDiffers =>
            "Without the full file EF Core generates different SQL for them, or none: an operation reads the model (seed data, column types, keys).",
        KeptGroup.BuildError => "The trimmed file did not compile: other code uses something it declares.",
        KeptGroup.Newest => "The newest files stay in full, so `dotnet ef migrations add` and `remove` work as before.",
        KeptGroup.Excluded => "Excluded with --exclude.",
        KeptGroup.SeveralMigrations => "One file holds the model of several migrations; one of them could not be restored alone.",
        KeptGroup.EnvironmentDependent =>
            "Up() or Down() reads the environment (clock, random values), so a SQL diff here proves nothing; the file and the one before it stay.",
        KeptGroup.BaselineThrows => "EF Core throws when it generates this script with the full files, so there is nothing to compare.",
        KeptGroup.NoDesigner => "No Designer file declares these migrations.",
        KeptGroup.NothingRemovable =>
            "Their entity statements share lines with comments, directives or other code, so they cannot be removed safely.",
        KeptGroup.NotOnMainBranch => $"The commit with the full version is not on {mainBranch} yet: push or merge it, then trim again.",
        KeptGroup.CannotRewrite => "The file has a shape the rewriter does not handle.",
        _ => "",
    };

    private static string Invariant(FormattableString value) => value.ToString(CultureInfo.InvariantCulture);
}
