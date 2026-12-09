using System.Security.Cryptography;
using MigrationTrimmer.Infrastructure;
using MigrationTrimmer.Manifest;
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
    public static async Task<VerifyReport> RunAsync(ProjectOptions options, TextWriter log, CancellationToken cancellationToken)
    {
        var migrationsProject = DotnetBuild.ResolveProjectFile(options.Project);
        var startupProject = DotnetBuild.ResolveProjectFile(options.StartupProject ?? options.Project);
        var repository = await GitRepository.DiscoverAsync(Path.GetDirectoryName(migrationsProject)!, cancellationToken)
            .ConfigureAwait(false);

        var manifests = TrimManifest.FindAll(Path.GetDirectoryName(migrationsProject)!);
        var entries = manifests.SelectMany(m => m.Files.Select(f => (Manifest: m, Key: f.Key, Entry: f.Value))).ToList();
        if (entries.Count == 0)
        {
            log.WriteLine($"No {TrimManifest.FileName} with entries found; nothing to verify.");
            return new VerifyReport(0, 0, []);
        }

        var mainBranch = await repository.ResolveMainBranchAsync(options.MainBranch, cancellationToken).ConfigureAwait(false);
        var head = await repository.GetHeadCommitAsync(cancellationToken).ConfigureAwait(false);

        // Read and check the full versions before building anything.
        // Three git processes per entry, independent of each other: run them in parallel.
        var fullVersions = await Concurrent.MapAsync(entries, async (item, token) =>
        {
            var (manifest, key, entry) = item;
            var realPath = manifest.AbsolutePathOf(key);
            var relative = repository.RelativePath(realPath);
            byte[] blob;
            try
            {
                blob = await repository.GetBlobAsync(entry.Commit, relative, token).ConfigureAwait(false);
            }
            catch (TrimmerException)
            {
                throw TrimmerException.Precondition(
                    $"The full version of '{relative}' (commit {entry.Commit}) is not in this clone. " +
                    "Fetch the full history (in CI: fetch-depth: 0).");
            }

            if (!string.Equals(Convert.ToHexStringLower(SHA256.HashData(blob)), entry.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw TrimmerException.Precondition($"'{relative}' at {entry.Commit} does not match the sha256 in {manifest.Path}.");
            }

            if (!await repository.IsAncestorAsync(entry.Commit, mainBranch, token).ConfigureAwait(false))
            {
                throw TrimmerException.Precondition(
                    $"Commit {entry.Commit} for '{relative}' is not reachable from {mainBranch}. " +
                    "After a squash merge or rebase, run `restore` and `trim` again on the merged branch.");
            }

            return (RealPath: realPath, Content: await repository.GetCheckoutContentAsync(entry.Commit, relative, token).ConfigureAwait(false));
        },
        cancellationToken).ConfigureAwait(false);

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

        log.WriteLine("Building with trimmed Designer files...");
        await workspace.BuildOrThrowAsync(restore: true, cancellationToken).ConfigureAwait(false);
        var trimmed = await workspace.GenerateSqlAsync(cancellationToken).ConfigureAwait(false);

        log.WriteLine($"Building with the full versions of {fullVersions.Length} Designer files...");
        foreach (var (realPath, content) in fullVersions)
        {
            await File.WriteAllBytesAsync(workspace.Map(realPath), content, cancellationToken).ConfigureAwait(false);
        }

        await workspace.BuildOrThrowAsync(restore: false, cancellationToken).ConfigureAwait(false);
        var full = await workspace.GenerateSqlAsync(cancellationToken).ConfigureAwait(false);

        return new VerifyReport(fullVersions.Length, full.Migrations.Count, full.Compare(trimmed));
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
