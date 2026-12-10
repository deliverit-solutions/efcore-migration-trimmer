using System.Xml.Linq;
using MigrationTrimmer.Infrastructure;

namespace MigrationTrimmer.Commands;

/// <summary>
/// What a temporary worktree lacks compared with the user's working tree, and how to fill it in.
/// A worktree holds the committed files only; the tool adds the files of initialized submodules
/// and the untracked files given with <c>--include</c>, and explains a build that still fails.
/// </summary>
internal static class WorktreeInputs
{
    // Build outputs and tool caches never belong in a worktree.
    private static readonly string[] SkippedDirectories = ["bin", "obj", ".git", ".vs"];

    // MSBuild uses the first of each it finds walking up from the project.
    private static readonly string[] FirstFoundAboveProject = ["Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props"];

    /// <summary>
    /// Copies into the worktree at <paramref name="commit"/> the tracked files of the initialized
    /// submodules and the files git does not track among the <paramref name="includes"/> (tracked
    /// ones already come from the commit). Only reads the user's tree.
    /// </summary>
    public static async Task CopyAsync(
        GitRepository repository, string worktreeRoot, string commit, IReadOnlyList<string> includes, CancellationToken cancellationToken)
    {
        // `git worktree add` leaves submodule folders empty, and initializing them there would clone
        // them again from their remotes. The user's initialized submodules are copied instead, after
        // checking that each is at the commit the superproject records and has no tracked changes
        // (`git status` in the superproject may hide both: submodule.<name>.ignore, diff.ignoreSubmodules).
        var submodules = await repository.GetSubmodulesAsync(commit, cancellationToken).ConfigureAwait(false);
        var initialized = new List<string>();
        foreach (var (path, recorded) in submodules)
        {
            var directory = Path.Combine(repository.Root, path.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(Path.Combine(directory, ".git")) && !Directory.Exists(Path.Combine(directory, ".git")))
            {
                continue; // not initialized: nothing to copy; a failing build explains what is missing
            }

            var submodule = await GitRepository.DiscoverAsync(directory, cancellationToken).ConfigureAwait(false);
            var head = await submodule.GetHeadCommitAsync(cancellationToken).ConfigureAwait(false);
            var changes = await submodule.GetTrackedChangesAsync(cancellationToken).ConfigureAwait(false);
            if (!string.Equals(head, recorded, StringComparison.OrdinalIgnoreCase) || changes.Count > 0)
            {
                throw TrimmerException.Precondition(
                    $"Submodule '{path}' is not at the commit the repository records ({recorded}) or has uncommitted changes, " +
                    "so the temporary worktree would not match the commit. Run `git submodule update`, or commit or stash its changes.");
            }

            initialized.Add(path);
        }

        foreach (var file in await repository.GetSubmoduleFilesAsync(initialized, cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var source = Path.Combine(repository.Root, file.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(source))
            {
                CopyFile(source, Path.Combine(worktreeRoot, file.Replace('/', Path.DirectorySeparatorChar)));
            }
        }

        foreach (var include in includes)
        {
            var source = Path.GetFullPath(include);
            string relative;
            try
            {
                relative = repository.RelativePath(source);
            }
            catch (TrimmerException)
            {
                throw TrimmerException.Precondition($"--include '{include}' is outside the git repository '{repository.Root}'.");
            }

            if (relative == "." || relative.Split('/').Contains(".git", StringComparer.OrdinalIgnoreCase))
            {
                throw TrimmerException.Precondition($"--include '{include}' must name a file or folder inside the repository, not its root or .git.");
            }

            if (!File.Exists(source) && !Directory.Exists(source))
            {
                throw TrimmerException.Precondition($"--include '{include}' does not exist.");
            }

            // Tracked files come from the commit, never from the user's tree (which may hold
            // uncommitted edits); inside a submodule they were copied above.
            var owner = initialized.FirstOrDefault(s => relative == s || relative.StartsWith(s + "/", StringComparison.Ordinal));
            var tracked = owner is null
                ? await repository.GetTrackedFilesAsync(relative, cancellationToken).ConfigureAwait(false)
                : (await (await GitRepository.DiscoverAsync(Path.Combine(repository.Root, owner), cancellationToken).ConfigureAwait(false))
                        .GetTrackedFilesAsync(relative == owner ? "." : relative[(owner.Length + 1)..], cancellationToken).ConfigureAwait(false))
                    .Select(f => owner + "/" + f)
                    .ToHashSet(StringComparer.Ordinal);

            if (File.Exists(source))
            {
                if (!tracked.Contains(relative))
                {
                    CopyFile(source, Path.Combine(worktreeRoot, relative.Replace('/', Path.DirectorySeparatorChar)));
                }
            }
            else
            {
                CopyUntracked(repository.Root, source, worktreeRoot, tracked, cancellationToken);
            }
        }
    }

    /// <summary>
    /// Lines that explain a failed worktree build: project references the worktree lacks and why,
    /// ignored files in the projects' folders, and MSBuild or NuGet files above the repository.
    /// Best effort: a git failure here never hides the build error.
    /// </summary>
    public static async Task<IReadOnlyList<string>> ExplainAsync(
        GitRepository repository,
        Func<string, string> mapToWorktree,
        IEnumerable<string> projectFiles,
        IReadOnlyList<string> includes,
        CancellationToken cancellationToken)
    {
        var lines = new List<string>();
        var visited = new HashSet<string>(Paths.Comparer);
        var startProjects = projectFiles.Select(Path.GetFullPath).ToList();
        var projects = new Queue<string>(startProjects);
        var projectDirectories = new List<string>();
        var reported = new List<string>(); // folders already named in a line above
        while (projects.TryDequeue(out var project))
        {
            if (!visited.Add(project))
            {
                continue;
            }

            projectDirectories.Add(Path.GetDirectoryName(project)!);
            foreach (var reference in ProjectReferences(project))
            {
                var by = Path.GetFileName(project);
                if (!IsInside(repository.Root, reference))
                {
                    lines.Add($"{reference} (referenced by {by}) is outside the repository; the worktree cannot contain it.");
                }
                else if (File.Exists(mapToWorktree(reference)))
                {
                    projects.Enqueue(reference);
                }
                else if (!File.Exists(reference))
                {
                    lines.Add($"{repository.RelativePath(reference)} (referenced by {by}) does not exist in your working tree either.");
                }
                else
                {
                    var relative = repository.RelativePath(reference);
                    var folder = Path.GetDirectoryName(reference)!;
                    reported.Add(repository.RelativePath(folder));
                    var ignored = await TryAsync(() => repository.IsIgnoredAsync(relative, cancellationToken)).ConfigureAwait(false);
                    lines.Add(ignored switch
                    {
                        true => $"{relative} (referenced by {by}) is ignored by git; add --include {ForCommandLine(folder)}",
                        false => $"{relative} (referenced by {by}) is not committed; commit it or add --include {ForCommandLine(folder)}",
                        null => $"{relative} (referenced by {by}) is not in the worktree; add --include {ForCommandLine(folder)}",
                    });
                    projects.Enqueue(reference);
                }
            }
        }

        var covered = includes.Select(i => Path.GetFullPath(i))
            .Where(i => IsInside(repository.Root, i))
            .Select(repository.RelativePath)
            .Concat(reported)
            .ToList();
        var ignoredFiles = new List<string>();
        foreach (var directory in projectDirectories.Where(d => IsInside(repository.Root, d)).Distinct(Paths.Comparer))
        {
            var paths = await TryAsync(() => repository.GetIgnoredAsync(repository.RelativePath(directory), cancellationToken))
                .ConfigureAwait(false) ?? [];
            foreach (var path in paths)
            {
                var trimmed = path.TrimEnd('/');
                // Hidden folders hold editor and tool state, not build inputs.
                if (!trimmed.Split('/').Any(segment => segment.StartsWith('.') || SkippedDirectories.Contains(segment, StringComparer.OrdinalIgnoreCase))
                    && !covered.Any(c => trimmed == c || trimmed.StartsWith(c + "/", StringComparison.Ordinal)))
                {
                    ignoredFiles.Add(ForCommandLine(Path.Combine(repository.Root, trimmed.Replace('/', Path.DirectorySeparatorChar))));
                }
            }
        }

        ignoredFiles = ignoredFiles.Distinct(StringComparer.Ordinal).ToList();
        if (ignoredFiles.Count > 0)
        {
            lines.Add("Ignored by git, so not in the worktree (add with --include if the build needs them): " +
                      string.Join(", ", ignoredFiles.Take(10)) +
                      (ignoredFiles.Count > 10 ? $" and {ignoredFiles.Count - 10} more" : ""));
        }

        lines.AddRange(FilesAboveRoot(repository.Root, startProjects));
        return lines;
    }

    /// <summary>
    /// MSBuild and NuGet files above the repository root that the user's builds use and the
    /// worktree's do not: every NuGet.config (NuGet merges them all), and a Directory.Build.props,
    /// Directory.Build.targets or Directory.Packages.props only when none of the same name lies
    /// between a project and the root (MSBuild stops at the first one it finds).
    /// </summary>
    internal static IReadOnlyList<string> FilesAboveRoot(string root, IReadOnlyList<string> projectFiles)
    {
        var shadowed = FirstFoundAboveProject
            .Where(name => projectFiles.All(project => HasFileBetween(Path.GetDirectoryName(project)!, root, name)))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var lines = new List<string>();
        for (var directory = Path.GetDirectoryName(root); directory is not null; directory = Path.GetDirectoryName(directory))
        {
            foreach (var file in FilesIn(directory))
            {
                var name = Path.GetFileName(file);
                var applies = name.Equals("NuGet.config", StringComparison.OrdinalIgnoreCase)
                              || (FirstFoundAboveProject.Contains(name, StringComparer.OrdinalIgnoreCase) && !shadowed.Contains(name));
                if (applies)
                {
                    lines.Add($"{file} is above the repository root: your builds use it, the worktree's do not.");
                    shadowed.Add(name); // only the nearest one is used
                }
            }
        }

        return lines;
    }

    /// <summary>The <c>ProjectReference</c> items of a project file, as full paths; items with MSBuild properties are skipped.</summary>
    internal static IReadOnlyList<string> ProjectReferences(string projectFile)
    {
        XDocument document;
        try
        {
            document = XDocument.Load(projectFile);
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or IOException or UnauthorizedAccessException)
        {
            return [];
        }

        var directory = Path.GetDirectoryName(projectFile)!;
        return document.Descendants()
            .Where(e => e.Name.LocalName == "ProjectReference")
            .Select(e => e.Attribute("Include")?.Value)
            .Where(include => !string.IsNullOrWhiteSpace(include) && !include.Contains('$', StringComparison.Ordinal))
            .SelectMany(include => include!.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Select(include => Path.GetFullPath(Path.Combine(directory, include.Replace('\\', Path.DirectorySeparatorChar))))
            .ToList();
    }

    /// <summary>A path as the user would type it here: relative to the current folder when inside it, otherwise full.</summary>
    internal static string ForCommandLine(string fullPath)
    {
        var relative = Path.GetRelativePath(Environment.CurrentDirectory, fullPath);
        return relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative) ? fullPath : relative;
    }

    private static async Task<T?> TryAsync<T>(Func<Task<T>> action)
    {
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (TrimmerException)
        {
            return default;
        }
    }

    private static async Task<bool?> TryAsync(Func<Task<bool>> action)
    {
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (TrimmerException)
        {
            return null;
        }
    }

    private static bool HasFileBetween(string from, string root, string name)
    {
        for (var directory = from; directory is not null && IsInside(root, directory); directory = Path.GetDirectoryName(directory))
        {
            if (FilesIn(directory).Any(f => Path.GetFileName(f).Equals(name, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }

    private static string[] FilesIn(string directory)
    {
        try
        {
            return Directory.GetFiles(directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static bool IsInside(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        return !relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative);
    }

    private static void CopyFile(string source, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(source, target, overwrite: true);
    }

    /// <summary>
    /// Copies the files below <paramref name="source"/> that git does not track. Skips bin, obj,
    /// .vs and .git (folders and gitfiles), and folder links (no loops); file links are followed.
    /// </summary>
    private static void CopyUntracked(
        string root, string source, string worktreeRoot, HashSet<string> tracked, CancellationToken cancellationToken)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = false, AttributesToSkip = 0 };
        foreach (var file in Directory.EnumerateFiles(source, "*", options))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (!Path.GetFileName(file).Equals(".git", StringComparison.OrdinalIgnoreCase) && !tracked.Contains(relative))
            {
                CopyFile(file, Path.Combine(worktreeRoot, relative.Replace('/', Path.DirectorySeparatorChar)));
            }
        }

        foreach (var directory in Directory.EnumerateDirectories(source, "*", options))
        {
            if (!SkippedDirectories.Contains(Path.GetFileName(directory), StringComparer.OrdinalIgnoreCase)
                && new DirectoryInfo(directory).LinkTarget is null)
            {
                CopyUntracked(root, directory, worktreeRoot, tracked, cancellationToken);
            }
        }
    }
}
