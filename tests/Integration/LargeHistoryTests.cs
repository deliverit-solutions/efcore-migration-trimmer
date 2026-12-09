using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using static System.FormattableString;

namespace MigrationTrimmer.IntegrationTests;

/// <summary>
/// Opt-in: trims a long history of the made-up library model and reports how much it removes
/// and how long each phase takes. Set EF_TRIM_LARGE_HISTORY to the number of migrations
/// (1 to 300); EF_TRIM_LARGE_HISTORY_PROVIDERS limits the providers (comma-separated);
/// EF_TRIM_RESULTS_DIRECTORY receives one Markdown file per provider.
/// The history is written by Fixtures/Library/Library.Generator with EF Core's migration
/// code generator (the same files `dotnet ef migrations add` writes, without one build per
/// migration).
/// </summary>
public sealed partial class LargeHistoryTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(Provider.All), MemberType = typeof(Provider))]
    public async Task A_long_history_trims_with_identical_sql(string providerName)
    {
        var steps = int.TryParse(Environment.GetEnvironmentVariable("EF_TRIM_LARGE_HISTORY"), CultureInfo.InvariantCulture, out var value)
            ? value
            : 0;
        Assert.SkipWhen(steps <= 0, "Set EF_TRIM_LARGE_HISTORY to the number of migrations to run this test.");
        var only = Environment.GetEnvironmentVariable("EF_TRIM_LARGE_HISTORY_PROVIDERS");
        Assert.SkipWhen(
            !string.IsNullOrEmpty(only) && !only.Split(',').Contains(providerName, StringComparer.OrdinalIgnoreCase),
            $"{providerName} is not in EF_TRIM_LARGE_HISTORY_PROVIDERS.");

        await using var repository = await FixtureRepository.CreateAsync(Token);
        var project = Path.Combine("Library", $"Library.{providerName}");
        var timer = Stopwatch.StartNew();
        await GenerateAsync(repository, providerName, steps, project);
        var generation = timer.Elapsed;
        await repository.CommitAllAsync($"{steps} library migrations", Token);

        var designers = Directory.GetFiles(Path.Combine(repository.PathOf(project), "Migrations"), "*.Designer.cs");
        var before = Measure(designers);
        var buildBefore = await MeasureBuildAsync(repository.PathOf(project), providerName);

        var trim = await RunTimedAsync(["trim", "--project", repository.PathOf(project), "--startup-project", repository.PathOf(project), "--build-arg=-m:1"]);
        Assert.True(trim.Result.ExitCode == ExitCodes.Success, trim.Result.ToString());
        var after = Measure(designers);
        var buildAfter = await MeasureBuildAsync(repository.PathOf(project), providerName);

        var verify = await RunTimedAsync(["verify", "--project", repository.PathOf(project), "--startup-project", repository.PathOf(project), "--build-arg=-m:1"]);
        Assert.True(verify.Result.ExitCode == ExitCodes.Success, verify.Result.ToString());

        var output = trim.Result.Output;
        var report = new StringBuilder()
            .AppendLine(Invariant($"## {providerName}: {steps} migrations"))
            .AppendLine()
            .AppendLine("| | Lines | Bytes |")
            .AppendLine("|---|---|---|")
            .AppendLine(Invariant($"| Designer files before | {before.Lines:N0} | {before.Bytes:N0} |"))
            .AppendLine(Invariant($"| Designer files after | {after.Lines:N0} | {after.Bytes:N0} |"))
            .AppendLine(Invariant($"| Removed | {Percent(before.Lines, after.Lines)} | {Percent(before.Bytes, after.Bytes)} |"))
            .AppendLine()
            .AppendLine("| Project build (full compile, median of 3) | Time | Assembly |")
            .AppendLine("|---|---|---|")
            .AppendLine(Invariant($"| Before trimming | {buildBefore.Time.TotalSeconds:F1} s | {buildBefore.AssemblyBytes:N0} bytes |"))
            .AppendLine(Invariant($"| After trimming | {buildAfter.Time.TotalSeconds:F1} s | {buildAfter.AssemblyBytes:N0} bytes |"))
            .AppendLine()
            .AppendLine(Invariant($"Files trimmed whole: {WholeCount().Count(output)}, partially: {PartialCount().Count(output)}, kept: {(KeptCount().Match(output) is { Success: true } k ? k.Groups[1].Value : "0")}."))
            .AppendLine()
            .AppendLine("| Phase (trim) | Starts at | Takes |")
            .AppendLine("|---|---|---|");
        var phases = trim.Lines.Where(l => IsPhase(l.Line)).ToList();
        for (var i = 0; i < phases.Count; i++)
        {
            var end = i + 1 < phases.Count ? phases[i + 1].Elapsed : trim.Total;
            report.AppendLine(Invariant($"| {phases[i].Line.Trim()} | {phases[i].Elapsed.TotalSeconds:F1} s | {(end - phases[i].Elapsed).TotalSeconds:F1} s |"));
        }

        report
            .AppendLine(Invariant($"| Total trim | | {trim.Total.TotalSeconds:F1} s |"))
            .AppendLine()
            .AppendLine(Invariant($"Generating the history: {generation.TotalSeconds:F1} s. verify: {verify.Total.TotalSeconds:F1} s."))
            .AppendLine(Invariant($"Machine: {Environment.ProcessorCount} logical processors, {RuntimeInformationText()}."));

        TestContext.Current.SendDiagnosticMessage(report.ToString());
        if (Environment.GetEnvironmentVariable("EF_TRIM_RESULTS_DIRECTORY") is { Length: > 0 } directory)
        {
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(
                Path.Combine(directory, Invariant($"large-history-{providerName}-{steps}.md")),
                report + "\n```\n" + output + "```\n",
                Token);
        }
    }

    private static async Task GenerateAsync(FixtureRepository repository, string provider, int steps, string project)
    {
        var generator = repository.PathOf(Path.Combine("Library", "Library.Generator"));
        var build = await FixtureRepository.DotnetAsync(generator, ["build", "-m:1", "-v:q", "-nologo"], Token);
        Assert.True(build.Succeeded, build.CombinedOutput);
        var run = await FixtureRepository.DotnetAsync(
            generator,
            ["run", "--no-build", "--", provider, steps.ToString(CultureInfo.InvariantCulture), repository.PathOf(project)],
            Token);
        Assert.True(run.Succeeded, run.CombinedOutput);
    }

    /// <summary>
    /// Compiles the whole project three times without incremental build (restore done once
    /// before) and returns the median time and the size of the built assembly.
    /// </summary>
    private static async Task<(TimeSpan Time, long AssemblyBytes)> MeasureBuildAsync(string projectDirectory, string provider)
    {
        var restore = await FixtureRepository.DotnetAsync(projectDirectory, ["restore", "-v:q", "-nologo"], Token);
        Assert.True(restore.Succeeded, restore.CombinedOutput);
        var times = new List<TimeSpan>();
        for (var i = 0; i < 3; i++)
        {
            var timer = Stopwatch.StartNew();
            var build = await FixtureRepository.DotnetAsync(
                projectDirectory, ["build", "--no-restore", "--no-incremental", "-m:1", "-v:q", "-nologo"], Token);
            times.Add(timer.Elapsed);
            Assert.True(build.Succeeded, build.CombinedOutput);
        }

        var assembly = Directory.GetFiles(Path.Combine(projectDirectory, "bin"), $"Library.{provider}.dll", SearchOption.AllDirectories).Single();
        return (times.Order().ElementAt(1), new FileInfo(assembly).Length);
    }

    private static async Task<(ToolResult Result, IReadOnlyList<(TimeSpan Elapsed, string Line)> Lines, TimeSpan Total)> RunTimedAsync(string[] args)
    {
        var timer = Stopwatch.StartNew();
        using var output = new TimedWriter(timer);
        using var error = new StringWriter();
        var code = await TrimmerApp.RunAsync(args, output, error, Token);
        return (new ToolResult(code, output.ToString(), error.ToString()), output.Lines, timer.Elapsed);
    }

    private static bool IsPhase(string line) =>
        line.EndsWith("...", StringComparison.Ordinal) || line.Contains(" pass ", StringComparison.Ordinal)
        || line.Contains("migrations for", StringComparison.Ordinal);

    private static (long Lines, long Bytes) Measure(IEnumerable<string> files) =>
        files.Aggregate((Lines: 0L, Bytes: 0L), (sum, f) => (sum.Lines + File.ReadAllLines(f).Length, sum.Bytes + new FileInfo(f).Length));

    private static string Percent(long before, long after) =>
        Invariant($"{before - after:N0} ({100.0 * (before - after) / before:F1}%)");

    private static string RuntimeInformationText() =>
        Invariant($"{System.Runtime.InteropServices.RuntimeInformation.OSDescription}, {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}");

    [GeneratedRegex(@"^  \d{14}_\w+\s+-[\d,]+ lines$", RegexOptions.Multiline)]
    private static partial Regex WholeCount();

    [GeneratedRegex(@"^  \d{14}_\w+\s+-[\d,]+ lines \(partial:", RegexOptions.Multiline)]
    private static partial Regex PartialCount();

    [GeneratedRegex(@"^Kept (\d+):", RegexOptions.Multiline)]
    private static partial Regex KeptCount();

    /// <summary>Records when each line was written.</summary>
    private sealed class TimedWriter(Stopwatch timer) : StringWriter(CultureInfo.InvariantCulture)
    {
        private readonly List<(TimeSpan, string)> lines = [];

        public IReadOnlyList<(TimeSpan Elapsed, string Line)> Lines => lines;

        public override void WriteLine(string? value)
        {
            lines.Add((timer.Elapsed, value ?? ""));
            base.WriteLine(value);
        }
    }
}
