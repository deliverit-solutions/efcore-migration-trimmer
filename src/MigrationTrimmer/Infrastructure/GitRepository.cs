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
        var output = await RunCheckedAsync(["log", "-1", "--format=%H", "--", relativePath], cancellationToken)
            .ConfigureAwait(false);
        var commit = output.Trim();
        return commit.Length == 0 ? null : commit;
    }

    /// <summary>
    /// Resolves the main branch: the explicit name when given, otherwise origin/HEAD,
    /// then the local branches main and master.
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

        var originHead = await RunAsync(["symbolic-ref", "--quiet", "--short", "refs/remotes/origin/HEAD"], cancellationToken)
            .ConfigureAwait(false);
        if (originHead.Succeeded && originHead.StandardOutput.Trim().Length > 0)
        {
            return originHead.StandardOutput.Trim();
        }

        foreach (var candidate in new[] { "main", "master" })
        {
            if (await RefExistsAsync(candidate, cancellationToken).ConfigureAwait(false))
            {
                return candidate;
            }
        }

        throw TrimmerException.Precondition("Could not find the main branch. Use --main-branch.");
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
        if (!result.Succeeded)
        {
            throw TrimmerException.Precondition($"git {string.Join(' ', args)} failed: {result.StandardError.Trim()}");
        }

        return result.StandardOutput;
    }

    private async Task<byte[]> GetBytesAsync(IEnumerable<string> arguments, CancellationToken cancellationToken)
    {
        var args = arguments.ToList();
        var startInfo = new System.Diagnostics.ProcessStartInfo("git")
        {
            WorkingDirectory = Root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in args)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = System.Diagnostics.Process.Start(startInfo)
                            ?? throw TrimmerException.Precondition("Could not start git.");
        using var buffer = new MemoryStream();
        var copy = process.StandardOutput.BaseStream.CopyToAsync(buffer, cancellationToken);
        var error = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        await copy.ConfigureAwait(false);
        if (process.ExitCode != 0)
        {
            throw TrimmerException.Precondition(
                $"git {string.Join(' ', args)} failed: {(await error.ConfigureAwait(false)).Trim()}");
        }

        return buffer.ToArray();
    }
}
