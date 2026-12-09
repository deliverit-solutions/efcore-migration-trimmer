using MigrationTrimmer.Sql;

namespace MigrationTrimmer.Commands;

/// <summary>
/// Decides which trimmed Designer files must get their full model back after a SQL difference.
/// EF Core generates Up of migration N with the target model of N and Down of N with the target
/// model of N-1 (Migrator.GenerateUpSql / GenerateDownSql in dotnet/efcore release/11.0).
/// </summary>
internal static class RestorePlanner
{
    public static IReadOnlyDictionary<string, string> FilesToRestore(
        IReadOnlyList<ScriptDifference> differences,
        IReadOnlyList<string> orderedIds,
        IReadOnlySet<string> trimmedIds)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var difference in differences)
        {
            var index = IndexOf(orderedIds, difference.MigrationId);
            string? owner;
            string reason;
            if (difference.Direction == Direction.Up)
            {
                owner = difference.MigrationId;
                reason = $"up() {difference.Reason}";
            }
            else
            {
                owner = index > 0 ? orderedIds[index - 1] : null;
                reason = $"down() of {difference.MigrationId} {difference.Reason}";
            }

            if (owner is not null && trimmedIds.Contains(owner))
            {
                result.TryAdd(owner, reason);
            }
        }

        return result;
    }

    private static int IndexOf(IReadOnlyList<string> ids, string id)
    {
        for (var i = 0; i < ids.Count; i++)
        {
            if (string.Equals(ids[i], id, StringComparison.Ordinal))
            {
                return i;
            }
        }

        throw new ArgumentException($"Unknown migration '{id}'.", nameof(id));
    }
}
