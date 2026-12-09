using System.Text;
using System.Text.Json;

namespace MigrationTrimmer.Manifest;

/// <summary>Where the full version of one trimmed Designer file lives in git history.</summary>
internal sealed record ManifestEntry(string Commit, string Sha256);

/// <summary>
/// <c>designer-trim.json</c>, kept next to a migration set and committed with the trimmed files.
/// Keys are paths relative to the manifest's directory, with forward slashes. The file is written
/// with sorted keys and one entry per line so that merges and reviews stay simple.
/// </summary>
internal sealed class TrimManifest
{
    public const string FileName = "designer-trim.json";
    public const int CurrentVersion = 1;

    private readonly SortedDictionary<string, ManifestEntry> _files = new(StringComparer.Ordinal);

    public TrimManifest(string path)
    {
        Path = path;
    }

    public string Path { get; }

    public string Directory => System.IO.Path.GetDirectoryName(Path)!;

    public IReadOnlyDictionary<string, ManifestEntry> Files => _files;

    public static TrimManifest Load(string path)
    {
        var manifest = new TrimManifest(path);
        if (!File.Exists(path))
        {
            return manifest;
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(File.ReadAllText(path));
        }
        catch (JsonException)
        {
            throw TrimmerException.Precondition($"'{path}' is not valid JSON.");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw TrimmerException.Precondition($"'{path}' is not a JSON object.");
            }

            if (!root.TryGetProperty("version", out var versionElement) || versionElement.ValueKind != JsonValueKind.Number)
            {
                throw TrimmerException.Precondition($"'{path}' has no version.");
            }

            if (!versionElement.TryGetInt32(out var version) || version < 1)
            {
                throw TrimmerException.Precondition($"'{path}' has an invalid version {versionElement.GetRawText()}.");
            }

            if (version > CurrentVersion)
            {
                throw TrimmerException.Precondition(
                    $"'{path}' was written by a newer version of the tool (manifest version {version}). Update the tool.");
            }

            if (root.TryGetProperty("files", out var files))
            {
                if (files.ValueKind != JsonValueKind.Object)
                {
                    throw TrimmerException.Precondition($"'{path}': \"files\" must be an object.");
                }

                foreach (var file in files.EnumerateObject())
                {
                    if (!IsValidKey(file.Name))
                    {
                        throw TrimmerException.Precondition(
                            $"'{path}': '{file.Name}' is not a .cs file path inside the manifest's directory.");
                    }

                    string? commit = null, sha = null;
                    if (file.Value.ValueKind == JsonValueKind.Object)
                    {
                        commit = file.Value.TryGetProperty("commit", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
                        sha = file.Value.TryGetProperty("sha256", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null;
                    }

                    if (string.IsNullOrEmpty(commit) || string.IsNullOrEmpty(sha))
                    {
                        throw TrimmerException.Precondition($"'{path}': entry '{file.Name}' needs commit and sha256.");
                    }

                    // Both values reach git as arguments: only full hex object names, never
                    // anything git could read as an option or a revision expression.
                    if (!IsHex(commit, 40) && !IsHex(commit, 64))
                    {
                        throw TrimmerException.Precondition(
                            $"'{path}': entry '{file.Name}' has commit '{commit}', which is not a full commit hash (40 or 64 hex digits).");
                    }

                    if (!IsHex(sha, 64))
                    {
                        throw TrimmerException.Precondition(
                            $"'{path}': entry '{file.Name}' has sha256 '{sha}', which is not 64 hex digits.");
                    }

                    manifest._files[file.Name] = new ManifestEntry(commit, sha);
                }
            }
        }

        return manifest;
    }

    private static bool IsHex(string value, int length) => value.Length == length && value.All(char.IsAsciiHexDigit);

    /// <summary>A relative path below the manifest's directory to a C# file: no rooting, no "..".</summary>
    internal static bool IsValidKey(string key) =>
        key.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
        && !key.Contains('\\', StringComparison.Ordinal)
        && !key.StartsWith('/')
        && !System.IO.Path.IsPathRooted(key)
        && key.Split('/').All(segment => segment.Length > 0 && segment != "." && segment != "..");

    /// <summary>Full paths of every file listed in a manifest under <paramref name="projectDirectory"/>.</summary>
    public static HashSet<string> ListedPaths(string projectDirectory) =>
        FindAll(projectDirectory).SelectMany(m => m.Files.Keys.Select(m.AbsolutePathOf)).ToHashSet(Infrastructure.Paths.Comparer);

    /// <summary>Finds every manifest under a project directory (bin and obj excluded).</summary>
    public static IReadOnlyList<TrimManifest> FindAll(string projectDirectory) =>
        Designers.MigrationSourceScanner.EnumerateDirectories(projectDirectory)
            .Select(d => System.IO.Path.Combine(d, FileName))
            .Where(File.Exists)
            .Select(Load)
            .ToList();

    public string KeyFor(string absoluteFilePath) =>
        System.IO.Path.GetRelativePath(Directory, absoluteFilePath).Replace('\\', '/');

    public string AbsolutePathOf(string key) =>
        System.IO.Path.GetFullPath(System.IO.Path.Combine(Directory, key.Replace('/', System.IO.Path.DirectorySeparatorChar)));

    public void Set(string key, ManifestEntry entry) => _files[key] = entry;

    public bool Remove(string key) => _files.Remove(key);

    /// <summary>Writes the manifest, or deletes it when it has no entries left.</summary>
    public void Save()
    {
        if (_files.Count == 0)
        {
            if (File.Exists(Path))
            {
                File.Delete(Path);
            }

            return;
        }

        File.WriteAllText(Path, Serialize(), new UTF8Encoding(false));
    }

    internal string Serialize()
    {
        var builder = new StringBuilder();
        builder.Append("{\n");
        builder.Append("  \"version\": ").Append(CurrentVersion).Append(",\n");
        builder.Append("  \"files\": {\n");
        var index = 0;
        foreach (var (key, entry) in _files)
        {
            builder.Append("    ").Append(Quote(key)).Append(": { \"commit\": ").Append(Quote(entry.Commit))
                .Append(", \"sha256\": ").Append(Quote(entry.Sha256)).Append(" }");
            builder.Append(++index < _files.Count ? ",\n" : "\n");
        }

        builder.Append("  }\n");
        builder.Append("}\n");
        return builder.ToString();
    }

    private static string Quote(string value) => JsonSerializer.Serialize(value, TrimmerJson.Default.String);
}
