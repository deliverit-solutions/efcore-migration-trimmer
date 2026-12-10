using System.Security.Cryptography;
using MigrationTrimmer.Infrastructure;
using MigrationTrimmer.Manifest;

namespace MigrationTrimmer.Commands;

/// <summary>Reads the full version of a trimmed file that a manifest entry records.</summary>
internal static class FullVersion
{
    /// <summary>
    /// The raw blob at the recorded commit, checked against the recorded sha256. Fails with a
    /// precondition error when the commit is not in this clone (a shallow clone) or the hash
    /// does not match.
    /// </summary>
    public static async Task<byte[]> ReadCheckedBlobAsync(
        GitRepository repository, ManifestEntry entry, string relativePath, string manifestPath, CancellationToken cancellationToken)
    {
        byte[] blob;
        try
        {
            blob = await repository.GetBlobAsync(entry.Commit, relativePath, cancellationToken).ConfigureAwait(false);
        }
        catch (TrimmerException)
        {
            throw TrimmerException.Precondition(
                $"The full version of '{relativePath}' (commit {entry.Commit}) is not in this clone. " +
                "Fetch the full history (in CI: fetch-depth: 0).");
        }

        if (!string.Equals(Convert.ToHexStringLower(SHA256.HashData(blob)), entry.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw TrimmerException.Precondition($"'{relativePath}' at {entry.Commit} does not match the sha256 in {manifestPath}.");
        }

        return blob;
    }
}
