namespace MigrationTrimmer.Infrastructure;

/// <summary>File path comparison as the file system does it: case-insensitive on Windows and macOS.</summary>
internal static class Paths
{
    public static StringComparer Comparer =>
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public static bool Same(string a, string b) => Comparer.Equals(Path.GetFullPath(a), Path.GetFullPath(b));
}
