using System.Security.Cryptography;
using MigrationTrimmer.Infrastructure;
using MigrationTrimmer.Manifest;

namespace MigrationTrimmer.Commands;

internal sealed record RestoreOptions(string Project, IReadOnlyList<string> Migrations, bool All);

/// <summary>`restore`: writes the full Designer files back from git history and removes their manifest entries.</summary>
internal static class RestoreCommand
{
    public static async Task<IReadOnlyList<string>> RunAsync(RestoreOptions options, CancellationToken cancellationToken)
    {
        if (options.All == (options.Migrations.Count > 0))
        {
            throw TrimmerException.Precondition("Use either --migration <id> or --all.");
        }

        var project = DotnetBuild.ResolveProjectFile(options.Project);
        var repository = await GitRepository.DiscoverAsync(Path.GetDirectoryName(project)!, cancellationToken)
            .ConfigureAwait(false);
        var manifests = TrimManifest.FindAll(Path.GetDirectoryName(project)!);

        var selected = manifests
            .SelectMany(m => m.Files.Select(f => (Manifest: m, Key: f.Key, Entry: f.Value)))
            .Where(e => options.All || options.Migrations.Any(id => KeyMatches(e.Key, id)))
            .ToList();

        var unmatched = options.Migrations
            .Where(id => !selected.Any(e => KeyMatches(e.Key, id)))
            .ToList();
        if (unmatched.Count > 0)
        {
            throw TrimmerException.Precondition("No trimmed Designer file for: " + string.Join(", ", unmatched));
        }

        // Fetch and check everything first, so a bad entry writes nothing.
        // Two git processes and a parse per entry, independent of each other: run them in parallel.
        var writes = await Concurrent.MapAsync(selected, async (item, token) =>
        {
            var (manifest, key, entry) = item;
            var path = manifest.AbsolutePathOf(key);
            var relative = repository.RelativePath(path);
            var blob = await repository.GetBlobAsync(entry.Commit, relative, token).ConfigureAwait(false);
            if (!string.Equals(Convert.ToHexStringLower(SHA256.HashData(blob)), entry.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw TrimmerException.Precondition($"'{relative}' at {entry.Commit} does not match the sha256 in {manifest.Path}.");
            }

            var content = await repository.GetCheckoutContentAsync(entry.Commit, relative, token).ConfigureAwait(false);
            // Do not overwrite local work: the file must still be a trim (whole or partial) of the full one.
            if (File.Exists(path))
            {
                var current = await File.ReadAllBytesAsync(path, token).ConfigureAwait(false);
                if (!current.AsSpan().SequenceEqual(content)
                    && !Designers.DesignerRewriter.IsTrimOf(
                        Designers.SourceFile.FromBytes(current).Text, Designers.SourceFile.FromBytes(content).Text))
                {
                    throw TrimmerException.Precondition(
                        $"'{relative}' has entity statements that differ from its full version; it was edited after trimming. " +
                        "Nothing was restored.");
                }
            }

            return (Manifest: manifest, Key: key, Path: path, Content: content);
        },
        cancellationToken).ConfigureAwait(false);

        foreach (var (manifest, key, path, content) in writes)
        {
            await File.WriteAllBytesAsync(path, content, cancellationToken).ConfigureAwait(false);
            manifest.Remove(key);
        }

        foreach (var manifest in writes.Select(w => w.Manifest).Distinct())
        {
            manifest.Save();
        }

        return writes.Select(w => w.Path).ToList();
    }

    /// <summary>Matches a manifest key by migration id, name or timestamp.</summary>
    internal static bool KeyMatches(string key, string value)
    {
        var fileName = key[(key.LastIndexOf('/') + 1)..];
        var id = fileName.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase)
            ? fileName[..^".Designer.cs".Length]
            : Path.GetFileNameWithoutExtension(fileName);
        return string.Equals(fileName, value, StringComparison.Ordinal) || TrimCommand.MatchesMigration(id, value);
    }
}
