namespace MigrationTrimmer.Infrastructure;

/// <summary>File path comparison as the file system does it: case-insensitive on Windows and macOS.</summary>
internal static class Paths
{
    public static StringComparer Comparer =>
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public static bool Same(string a, string b) => Comparer.Equals(Path.GetFullPath(a), Path.GetFullPath(b));

    /// <summary>
    /// The temp folder with its symbolic links resolved. On macOS it lies behind one
    /// (/var -> /private/var, /tmp -> /private/tmp); a worktree under the link path gets each
    /// project into the restore graph under two paths, and ProjectReferences of
    /// ProjectReferences then never reach the compiler.
    /// </summary>
    public static string TempDirectory => ResolveLinks(Path.GetTempPath());

    /// <summary><paramref name="path"/> with every symbolic link in it resolved (the part that exists).</summary>
    public static string ResolveLinks(string path)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full)!;
        var current = root;
        foreach (var part in full[root.Length..].Split(
                     [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
        {
            var next = Path.Combine(current, part);
            FileSystemInfo? target = null;
            try
            {
                target = Directory.Exists(next) ? new DirectoryInfo(next).ResolveLinkTarget(returnFinalTarget: true) : null;
            }
            catch (IOException)
            {
                // A link loop or an unreadable link: keep the path as given.
            }

            // A link target may itself lie below other links. A loop never gets here:
            // Directory.Exists is false for it.
            current = target is null ? next : ResolveLinks(target.FullName);
        }

        return current;
    }
}
