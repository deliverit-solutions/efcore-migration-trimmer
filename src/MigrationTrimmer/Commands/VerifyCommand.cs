using MigrationTrimmer.Designers;
using MigrationTrimmer.Infrastructure;
using MigrationTrimmer.Manifest;
using MigrationTrimmer.Reporting;
using MigrationTrimmer.Sql;

namespace MigrationTrimmer.Commands;

internal sealed record VerifyReport(int FilesChecked, int MigrationsCompared, IReadOnlyList<ScriptDifference> Differences);

/// <summary>
/// `verify`: generates SQL with the trimmed files and with the full files from the manifest,
/// under the EF Core and provider versions the project uses now, and compares them.
/// Never modifies the user's working tree.
/// </summary>
internal static class VerifyCommand
{
    public static async Task<VerifyReport> RunAsync(ProjectOptions options, Reporter reporter, CancellationToken cancellationToken)
    {
        var migrationsProject = DotnetBuild.ResolveProjectFile(options.Project);
        var startupProject = DotnetBuild.ResolveProjectFile(options.StartupProject ?? options.Project);
        var projectDirectory = Path.GetDirectoryName(migrationsProject)!;
        var repository = await GitRepository.DiscoverAsync(projectDirectory, cancellationToken).ConfigureAwait(false);

        var manifests = TrimManifest.FindAll(projectDirectory);
        var entries = manifests.SelectMany(m => m.Files.Select(f => (Manifest: m, Key: f.Key, Entry: f.Value))).ToList();
        if (entries.Count == 0)
        {
            reporter.Line($"No {TrimManifest.FileName} with entries found; nothing to verify.");
            return new VerifyReport(0, 0, []);
        }

        var mainBranch = await repository.ResolveMainBranchAsync(options.MainBranch, cancellationToken).ConfigureAwait(false);
        reporter.Line($"Full versions must be on {mainBranch}.");
        var step = reporter.Start($"Reading the full versions of {entries.Count} trimmed files from git history");
        var head = await repository.GetHeadCommitAsync(cancellationToken).ConfigureAwait(false);

        // Read and check the full versions before building anything.
        // Three git processes per entry, independent of each other: run them in parallel.
        var fullVersions = await Concurrent.MapAsync(entries, async (item, token) =>
        {
            var (manifest, key, entry) = item;
            var realPath = manifest.AbsolutePathOf(key);
            var relative = repository.RelativePath(realPath);
            await FullVersion.ReadCheckedBlobAsync(repository, entry, relative, manifest.Path, token).ConfigureAwait(false);

            if (!await repository.IsAncestorAsync(entry.Commit, mainBranch, token).ConfigureAwait(false))
            {
                throw TrimmerException.Precondition(
                    $"Commit {entry.Commit} for '{relative}' is not reachable from {mainBranch}. " +
                    "After a squash merge or rebase, run `restore` and `trim` again on the merged branch.");
            }

            return (RealPath: realPath, Relative: relative, entry.Commit,
                Content: await repository.GetCheckoutContentAsync(entry.Commit, relative, token).ConfigureAwait(false));
        },
        cancellationToken).ConfigureAwait(false);

        foreach (var file in fullVersions.OrderBy(f => f.Relative, StringComparer.Ordinal))
        {
            step.Detail($"{file.Relative}  full version from {file.Commit[..Math.Min(12, file.Commit.Length)]}");
        }

        step.Complete();

        step = reporter.Start("Building with the trimmed Designer files and generating SQL");
        await using var workspace = await Workspace.CreateAsync(
                repository, head, options, migrationsProject, startupProject, cancellationToken)
            .ConfigureAwait(false);

        // The worktree starts at HEAD; bring in the current (possibly uncommitted) trimmed files and manifests.
        foreach (var manifest in manifests)
        {
            CopyIntoWorkspace(workspace, manifest.Path);
            foreach (var key in manifest.Files.Keys)
            {
                CopyIntoWorkspace(workspace, manifest.AbsolutePathOf(key));
            }
        }

        step.SetStatus("building");
        await workspace.BuildOrThrowAsync(restore: true, cancellationToken).ConfigureAwait(false);
        step.SetStatus("generating SQL");
        var trimmed = await workspace.GenerateSqlAsync(cancellationToken, step.Runs(0, 1)).ConfigureAwait(false);
        step.Complete($"{trimmed.Migrations.Count} migrations");

        step = reporter.Start($"Building with the full versions of {fullVersions.Length} Designer files and generating SQL");
        step.SetStatus("building");
        foreach (var file in fullVersions)
        {
            await File.WriteAllBytesAsync(workspace.Map(file.RealPath), file.Content, cancellationToken).ConfigureAwait(false);
        }

        await workspace.BuildOrThrowAsync(restore: false, cancellationToken).ConfigureAwait(false);
        step.SetStatus("generating SQL");
        var full = await workspace.GenerateSqlAsync(cancellationToken, step.Runs(0, 1)).ConfigureAwait(false);
        step.Complete($"{full.Migrations.Count} migrations");

        var all = full.Compare(trimmed);
        if (all.Count == 0)
        {
            return new VerifyReport(fullVersions.Length, full.Migrations.Count, all);
        }

        // Migrations whose Up/Down reads the environment may generate different SQL on every run;
        // a difference there is left out when the model its script uses is not trimmed
        // (RestorePlanner.WithoutEnvironmentNoise, the same rule as in trim).
        var scan = MigrationSourceScanner.Scan(projectDirectory);
        var designers = scan.DesignersOf(full.ContextType, full.Ids);
        var trimmedPaths = fullVersions.Select(f => f.RealPath).ToHashSet(Paths.Comparer);
        var trimmedIds = designers.Where(d => trimmedPaths.Contains(Path.GetFullPath(d.Path))).Select(d => d.MigrationId)
            .ToHashSet(StringComparer.Ordinal);
        var differences = RestorePlanner.WithoutEnvironmentNoise(all, full.Ids, scan.EnvironmentDependentIds(designers), trimmedIds);
        if (all.Count > differences.Count)
        {
            reporter.Line($"Left out {all.Count - differences.Count} script(s) of migrations that read the environment and whose models are not trimmed.");
            foreach (var leftOut in all.Except(differences))
            {
                reporter.Detail($"{leftOut.MigrationId} {(leftOut.Direction == Direction.Up ? "up" : "down")}: {leftOut.Reason}");
            }
        }

        return new VerifyReport(fullVersions.Length, full.Migrations.Count, differences);
    }

    private static void CopyIntoWorkspace(Workspace workspace, string realPath)
    {
        if (!File.Exists(realPath))
        {
            throw TrimmerException.Precondition($"'{realPath}' is listed in the manifest but does not exist.");
        }

        var target = workspace.Map(realPath);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(realPath, target, overwrite: true);
    }
}
