using System.Text.Json;
using System.Text.RegularExpressions;

namespace MigrationTrimmer.Infrastructure;

internal sealed record BuildSettings(string Configuration, string? Framework, IReadOnlyList<string>? ExtraArgs = null);

/// <summary>Build outputs of a project, read from MSBuild after a build.</summary>
internal sealed record ProjectOutputs(
    string TargetPath,
    string? DepsFilePath,
    string? RuntimeConfigPath,
    string? NuGetPackageRoot);

internal sealed record CompilerError(string File, int Line, string Code, string Message)
{
    public override string ToString() => $"{File}({Line}): {Code}: {Message}";
}

internal sealed record BuildResult(bool Succeeded, IReadOnlyList<CompilerError> Errors, string Output);

internal static partial class DotnetBuild
{
    /// <summary>Accepts a project file or a directory with exactly one project file.</summary>
    public static string ResolveProjectFile(string path)
    {
        var full = Path.GetFullPath(path);
        if (File.Exists(full))
        {
            return full;
        }

        if (!Directory.Exists(full))
        {
            throw TrimmerException.Precondition($"Project '{path}' does not exist.");
        }

        var projects = Directory.GetFiles(full, "*.*proj", SearchOption.TopDirectoryOnly)
            .Where(p => p.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            .ToList();
        return projects.Count switch
        {
            1 => projects[0],
            0 => throw TrimmerException.Precondition($"No .csproj file in '{path}'."),
            _ => throw TrimmerException.Precondition(
                $"More than one .csproj file in '{path}'. Pass the project file instead."),
        };
    }

    public static async Task<BuildResult> BuildAsync(
        string projectFile, BuildSettings settings, bool restore, CancellationToken cancellationToken)
    {
        var arguments = new List<string>
        {
            "build", projectFile,
            "--configuration", settings.Configuration,
            "-nologo", "-tl:off", "-nodeReuse:false", "-clp:NoSummary", "-v:q",
        };
        if (settings.Framework is not null)
        {
            arguments.AddRange(["--framework", settings.Framework]);
        }

        if (!restore)
        {
            arguments.Add("--no-restore");
        }

        arguments.AddRange(settings.ExtraArgs ?? []);

        var result = await ProcessRunner.RunAsync(
                "dotnet", arguments, Path.GetDirectoryName(projectFile)!, cancellationToken)
            .ConfigureAwait(false);
        var errors = ParseErrors(result.CombinedOutput);
        return new BuildResult(result.Succeeded, errors, result.CombinedOutput);
    }

    public static async Task<ProjectOutputs> GetOutputsAsync(
        string projectFile, BuildSettings settings, CancellationToken cancellationToken)
    {
        var arguments = new List<string>
        {
            "msbuild", projectFile, "-nologo",
            "-getProperty:TargetPath",
            "-getProperty:ProjectDepsFilePath",
            "-getProperty:ProjectRuntimeConfigFilePath",
            "-getProperty:NuGetPackageRoot",
            "-getProperty:TargetFramework",
            "-getProperty:TargetFrameworks",
            $"-property:Configuration={settings.Configuration}",
        };
        if (settings.Framework is not null)
        {
            arguments.Add($"-property:TargetFramework={settings.Framework}");
        }

        // Properties passed to the build (e.g. -p:RuntimeIdentifier=...) change the output paths too.
        arguments.AddRange((settings.ExtraArgs ?? []).Where(IsPropertyArgument));

        var result = await ProcessRunner.RunAsync(
                "dotnet", arguments, Path.GetDirectoryName(projectFile)!, cancellationToken)
            .ConfigureAwait(false);
        if (!result.Succeeded)
        {
            throw TrimmerException.Build($"Could not read project properties of '{projectFile}':\n{result.CombinedOutput.Trim()}");
        }

        using var json = JsonDocument.Parse(result.StandardOutput);
        var properties = json.RootElement.GetProperty("Properties");
        string? Get(string name) =>
            properties.TryGetProperty(name, out var value) && value.GetString() is { Length: > 0 } s ? s : null;

        var targetPath = Get("TargetPath");
        if (targetPath is null || Get("TargetFramework") is null)
        {
            throw TrimmerException.Precondition(
                $"'{Path.GetFileName(projectFile)}' targets several frameworks ({Get("TargetFrameworks")}). Use --framework.");
        }

        return new ProjectOutputs(
            targetPath,
            Get("ProjectDepsFilePath"),
            Get("ProjectRuntimeConfigFilePath"),
            Get("NuGetPackageRoot"));
    }

    internal static bool IsPropertyArgument(string argument) =>
        argument.StartsWith("-p:", StringComparison.OrdinalIgnoreCase)
        || argument.StartsWith("/p:", StringComparison.OrdinalIgnoreCase)
        || argument.StartsWith("-property:", StringComparison.OrdinalIgnoreCase)
        || argument.StartsWith("/property:", StringComparison.OrdinalIgnoreCase)
        || argument.StartsWith("--property:", StringComparison.OrdinalIgnoreCase);

    internal static IReadOnlyList<CompilerError> ParseErrors(string output)
    {
        var errors = new List<CompilerError>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in ErrorLine().Matches(output))
        {
            var error = new CompilerError(
                match.Groups["file"].Value.Trim(),
                int.Parse(match.Groups["line"].Value, System.Globalization.CultureInfo.InvariantCulture),
                match.Groups["code"].Value,
                match.Groups["message"].Value.Trim());
            if (seen.Add(error.ToString()))
            {
                errors.Add(error);
            }
        }

        return errors;
    }

    /// <summary>
    /// Error lines without a source location (e.g. "App.csproj : error NU1101: ...") and
    /// warnings about missing referenced projects (MSB9008), deduplicated, in output order.
    /// </summary>
    internal static IReadOnlyList<string> ParseOtherProblems(string output)
    {
        var problems = new List<string>();
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.TrimEnd('\r').Trim();
            if ((line.Contains(": error ", StringComparison.Ordinal) || line.Contains("warning MSB9008", StringComparison.Ordinal))
                && !ErrorLine().IsMatch(line)
                && !problems.Contains(line, StringComparer.Ordinal))
            {
                problems.Add(line);
            }
        }

        return problems;
    }

    // e.g. /src/Migrations/X.Designer.cs(12,5): error CS1002: ; expected [/src/App.csproj]
    // The path may itself contain parentheses (C:\Users\Jan (Admin)\...): match lazily up to
    // the first "(line,column): error".
    [GeneratedRegex(@"^(?<file>[^\r\n]+?)\((?<line>\d+),\d+(?:,\d+,\d+)?\): error (?<code>[A-Z]+\d+): (?<message>[^\r\n]*?)(?: \[[^\]\r\n]*\])?\r?$", RegexOptions.Multiline)]
    private static partial Regex ErrorLine();
}
