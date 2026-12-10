using System.Security.Cryptography;

namespace MigrationTrimmer.Infrastructure;

/// <summary>Git operations the tool needs, run through the git CLI.</summary>
internal sealed class GitRepository
{
    private GitRepository(string root)
    {
        Root = root;
    }

    /// <summary>Absolute path of the working tree root.</summary>
    public string Root { get; }

    public static async Task<GitRepository> DiscoverAsync(string directory, CancellationToken cancellationToken)
    {
        var full = Path.GetFullPath(directory);
        var result = await ProcessRunner.RunAsync("git", ["rev-parse", "--show-prefix"], full, cancellationToken)
            .ConfigureAwait(false);
        if (!result.Succeeded)
        {
            throw TrimmerException.Precondition($"'{directory}' is not inside a git repository.");
        }

        // Derive the root from the path as the user wrote it, not from --show-toplevel: git resolves
        // symlinks (e.g. /var -> /private/var on macOS) and the paths would no longer line up.
        var prefix = result.StandardOutput.Trim().TrimEnd('/');
        var depth = prefix.Length == 0 ? 0 : prefix.Split('/').Length;
        var root = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        for (var i = 0; i < depth; i++)
        {
            root = Path.GetDirectoryName(root)!;
        }

        return new GitRepository(root);
    }

    /// <summary>Repository-relative path with forward slashes, as git expects.</summary>
    public string RelativePath(string absolutePath)
    {
        var relative = Path.GetRelativePath(Root, Path.GetFullPath(absolutePath));
        if (relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative))
        {
            throw TrimmerException.Precondition($"'{absolutePath}' is outside the git repository '{Root}'.");
        }

        return relative.Replace('\\', '/');
    }

    public async Task<IReadOnlyList<string>> GetTrackedChangesAsync(CancellationToken cancellationToken)
    {
        var output = await RunCheckedAsync(["status", "--porcelain", "--untracked-files=no"], cancellationToken)
            .ConfigureAwait(false);
        return output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    public async Task<string> GetHeadCommitAsync(CancellationToken cancellationToken) =>
        (await RunCheckedAsync(["rev-parse", "HEAD"], cancellationToken).ConfigureAwait(false)).Trim();

    /// <summary>The last commit that changed <paramref name="relativePath"/>, or null when it is not committed.</summary>
    public async Task<string?> GetLastCommitTouchingAsync(string relativePath, CancellationToken cancellationToken)
    {
        // rev-list is plumbing: unlike `git log`, its output does not depend on log.* settings
        // (log.showSignature would add gpg lines).
        var output = await RunCheckedAsync(["rev-list", "-1", "HEAD", "--", relativePath], cancellationToken)
            .ConfigureAwait(false);
        var commit = output.Trim();
        return commit.Length == 0 ? null : commit;
    }

    /// <summary>
    /// Resolves the branch whose history must hold the full Designer files: the explicit name
    /// when given, otherwise the upstream of the current branch (e.g. origin/develop when working on
    /// develop), then origin/HEAD, then the local branches main and master.
    /// </summary>
    public async Task<string> ResolveMainBranchAsync(string? explicitName, CancellationToken cancellationToken)
    {
        if (explicitName is not null)
        {
            if (!await RefExistsAsync(explicitName, cancellationToken).ConfigureAwait(false))
            {
                throw TrimmerException.Precondition($"Branch '{explicitName}' does not exist.");
            }

            return explicitName;
        }

        // The branch being worked on, as pushed: a full version that is only in local commits is
        // not on it yet, so its file is kept until the commit is pushed.
        var upstream = await RunAsync(["rev-parse", "--abbrev-ref", "--symbolic-full-name", "@{upstream}"], cancellationToken)
            .ConfigureAwait(false);
        if (upstream.Succeeded && upstream.StandardOutput.Trim() is { Length: > 0 } tracked
            && await RefExistsAsync(tracked, cancellationToken).ConfigureAwait(false))
        {
            return tracked;
        }

        // Said in every error below: the usual cause is a new local branch that was never pushed.
        var current = await RunAsync(["symbolic-ref", "--quiet", "--short", "HEAD"], cancellationToken).ConfigureAwait(false);
        var noUpstream = current.Succeeded && current.StandardOutput.Trim() is { Length: > 0 } branch
            ? $"The current branch '{branch}' has no upstream, so the main branch cannot be taken from it. "
            : "HEAD is not on a branch, so the main branch cannot be taken from its upstream. ";
        const string NameIt = "Name the branch that holds the full Designer files with --main-branch (e.g. --main-branch origin/develop).";

        var originHead = await RunAsync(["symbolic-ref", "--quiet", "--short", "refs/remotes/origin/HEAD"], cancellationToken)
            .ConfigureAwait(false);
        if (originHead.Succeeded && originHead.StandardOutput.Trim().Length > 0)
        {
            // origin/HEAD is set at clone time and never updated: it may still name a branch the
            // remote renamed or deleted. Guessing another branch could pass a wrong one; ask.
            var target = originHead.StandardOutput.Trim();
            if (!await RefExistsAsync(target, cancellationToken).ConfigureAwait(false))
            {
                throw TrimmerException.Precondition(
                    noUpstream +
                    $"origin/HEAD points to '{target}', which does not exist (the remote's default branch was probably " +
                    "renamed or deleted; `git remote set-head origin --auto` updates it). " + NameIt);
            }

            return target;
        }

        foreach (var candidate in new[] { "main", "master" })
        {
            if (await RefExistsAsync(candidate, cancellationToken).ConfigureAwait(false))
            {
                return candidate;
            }
        }

        throw TrimmerException.Precondition(noUpstream + "There is no origin/HEAD, main or master either. " + NameIt);
    }

    public async Task<bool> IsAncestorAsync(string commit, string branch, CancellationToken cancellationToken)
    {
        var result = await RunAsync(["merge-base", "--is-ancestor", commit, branch], cancellationToken).ConfigureAwait(false);
        return result.ExitCode switch
        {
            0 => true,
            1 => false,
            _ => throw TrimmerException.Precondition($"git merge-base failed: {result.StandardError.Trim()}"),
        };
    }

    /// <summary>Raw blob bytes of a file at a commit (no line-ending or filter conversion).</summary>
    public async Task<byte[]> GetBlobAsync(string commit, string relativePath, CancellationToken cancellationToken) =>
        await GetBytesAsync(["cat-file", "blob", $"{commit}:{relativePath}"], cancellationToken).ConfigureAwait(false);

    /// <summary>File content at a commit as a checkout would write it (eol and filters applied).</summary>
    public async Task<byte[]> GetCheckoutContentAsync(string commit, string relativePath, CancellationToken cancellationToken) =>
        await GetBytesAsync(["cat-file", "--filters", $"{commit}:{relativePath}"], cancellationToken).ConfigureAwait(false);

    public async Task<string> GetBlobSha256Async(string commit, string relativePath, CancellationToken cancellationToken)
    {
        var blob = await GetBlobAsync(commit, relativePath, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexStringLower(SHA256.HashData(blob));
    }

    /// <summary>The submodules <paramref name="commit"/> records (gitlinks), top level only, with their commits.</summary>
    public async Task<IReadOnlyList<(string Path, string Commit)>> GetSubmodulesAsync(string commit, CancellationToken cancellationToken)
    {
        // `ls-tree -r` lines: "<mode> <type> <object>\t<path>"; gitlinks have mode 160000 and type commit.
        var output = await RunCheckedAsync(["ls-tree", "-r", "-z", commit], cancellationToken).ConfigureAwait(false);
        return output.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Where(entry => entry.StartsWith("160000 commit ", StringComparison.Ordinal))
            .Select(entry =>
            {
                var tab = entry.IndexOf('\t', StringComparison.Ordinal);
                return (Path: entry[(tab + 1)..], Commit: entry["160000 commit ".Length..tab]);
            })
            .ToList();
    }

    /// <summary>Repository-relative paths of the files git tracks below <paramref name="relativePath"/> (or that file).</summary>
    public async Task<HashSet<string>> GetTrackedFilesAsync(string relativePath, CancellationToken cancellationToken)
    {
        var output = await RunCheckedAsync(["ls-files", "-z", "--", relativePath], cancellationToken).ConfigureAwait(false);
        return output.Split('\0', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// Repository-relative paths of the tracked files inside initialized submodules (nested ones
    /// included). A submodule that is not initialized contributes nothing.
    /// </summary>
    public async Task<IReadOnlyList<string>> GetSubmoduleFilesAsync(IReadOnlyList<string> submodulePaths, CancellationToken cancellationToken)
    {
        if (submodulePaths.Count == 0)
        {
            return [];
        }

        var output = await RunCheckedAsync(["ls-files", "-z", "--recurse-submodules", "--", .. submodulePaths], cancellationToken)
            .ConfigureAwait(false);
        return output.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Where(path => submodulePaths.Any(sub => path.StartsWith(sub + "/", StringComparison.Ordinal)))
            .ToList();
    }

    /// <summary>True when git ignores <paramref name="relativePath"/> (.gitignore, info/exclude, core.excludesFile).</summary>
    public async Task<bool> IsIgnoredAsync(string relativePath, CancellationToken cancellationToken)
    {
        var result = await RunAsync(["check-ignore", "-q", "--", relativePath], cancellationToken).ConfigureAwait(false);
        return result.ExitCode switch
        {
            0 => true,
            1 => false,
            _ => throw TrimmerException.Precondition($"git check-ignore failed: {result.StandardError.Trim()}"),
        };
    }

    /// <summary>
    /// Ignored files below <paramref name="relativeDirectory"/>, repository-relative; a wholly
    /// ignored directory is listed once, with a trailing slash.
    /// </summary>
    public async Task<IReadOnlyList<string>> GetIgnoredAsync(string relativeDirectory, CancellationToken cancellationToken)
    {
        var output = await RunCheckedAsync(
                ["ls-files", "-z", "--others", "--ignored", "--exclude-standard", "--directory", "--", relativeDirectory],
                cancellationToken)
            .ConfigureAwait(false);
        return output.Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    public async Task AddWorktreeAsync(string path, string commit, CancellationToken cancellationToken) =>
        await RunCheckedAsync(["worktree", "add", "--detach", path, commit], cancellationToken).ConfigureAwait(false);

    /// <summary>Removes a temporary worktree. Never throws: cleanup must not hide the real error.</summary>
    public async Task RemoveWorktreeAsync(string path)
    {
        try
        {
            await RunAsync(["worktree", "remove", "--force", path], CancellationToken.None).ConfigureAwait(false);
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }

            await RunAsync(["worktree", "prune"], CancellationToken.None).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Cleanup must never replace the original error.
        catch (Exception)
#pragma warning restore CA1031
        {
            // Best effort; `git worktree prune` cleans up later.
        }
    }

    private async Task<bool> RefExistsAsync(string name, CancellationToken cancellationToken) =>
        (await RunAsync(["rev-parse", "--verify", "--quiet", name + "^{commit}"], cancellationToken).ConfigureAwait(false))
        .Succeeded;

    private Task<ProcessResult> RunAsync(IEnumerable<string> arguments, CancellationToken cancellationToken) =>
        ProcessRunner.RunAsync("git", arguments, Root, cancellationToken);

    private async Task<string> RunCheckedAsync(IEnumerable<string> arguments, CancellationToken cancellationToken)
    {
        var args = arguments.ToList();
        var result = await RunAsync(args, cancellationToken).ConfigureAwait(false);
        ThrowIfFailed(args, result.ExitCode, result.StandardError);
        return result.StandardOutput;
    }

    private async Task<byte[]> GetBytesAsync(IEnumerable<string> arguments, CancellationToken cancellationToken)
    {
        var args = arguments.ToList();
        var (exitCode, output, error) = await ProcessRunner.RunBytesAsync("git", args, Root, cancellationToken).ConfigureAwait(false);
        ThrowIfFailed(args, exitCode, error);
        return output;
    }

    private static void ThrowIfFailed(IEnumerable<string> arguments, int exitCode, string standardError)
    {
        if (exitCode != 0)
        {
            throw TrimmerException.Precondition($"git {string.Join(' ', arguments)} failed: {standardError.Trim()}");
        }
    }
}
