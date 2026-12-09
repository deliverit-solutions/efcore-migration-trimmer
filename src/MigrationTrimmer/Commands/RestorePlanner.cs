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
            if (ModelOf(difference, orderedIds) is { } owner && trimmedIds.Contains(owner))
            {
                result.TryAdd(owner, difference.Direction == Direction.Up
                    ? $"up() {difference.Reason}"
                    : $"down() of {difference.MigrationId} {difference.Reason}");
            }
        }

        return result;
    }

    /// <summary>
    /// The migration whose target model the script was generated with: up(N) uses N, down(N)
    /// uses N-1 (null for the first migration, whose down script uses no model).
    /// </summary>
    public static string? ModelOf(ScriptDifference difference, IReadOnlyList<string> orderedIds)
    {
        if (difference.Direction == Direction.Up)
        {
            return difference.MigrationId;
        }

        var index = IndexOf(orderedIds, difference.MigrationId);
        return index > 0 ? orderedIds[index - 1] : null;
    }

    /// <summary>
    /// Leaves out differences in migrations whose Up/Down reads the environment (their SQL may
    /// change on every run) when the model their script uses is not trimmed: trimming cannot
    /// have caused them. Used by both <c>trim</c> and <c>verify</c>.
    /// </summary>
    public static IReadOnlyList<ScriptDifference> WithoutEnvironmentNoise(
        IReadOnlyList<ScriptDifference> differences,
        IReadOnlyList<string> orderedIds,
        IReadOnlyDictionary<string, string> environmentDependent,
        IReadOnlySet<string> trimmedIds) =>
        differences
            .Where(d => !environmentDependent.ContainsKey(d.MigrationId)
                        || ModelOf(d, orderedIds) is { } model && trimmedIds.Contains(model))
            .ToList();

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
