namespace MigrationTrimmer.Sql;

internal enum Direction
{
    Up,
    Down,
}

/// <summary>Which kind of script: the default one, or the one `dotnet ef migrations script --idempotent` writes.</summary>
internal enum ScriptKind
{
    Default,
    Idempotent,
}

/// <summary>The generated script of one direction of one migration, or the error it threw.</summary>
internal sealed record ScriptOutcome(byte[]? Bytes, string? Error)
{
    public bool Failed => Error is not null;

    public string? Sql => Bytes is null ? null : System.Text.Encoding.UTF8.GetString(Bytes);

    public static ScriptOutcome FromSql(string sql) => new(System.Text.Encoding.UTF8.GetBytes(sql), null);

    public static ScriptOutcome FromError(string error) => new(null, error);

    /// <summary>
    /// Byte-for-byte equality of the scripts. Two failures are equal only when they fail with the
    /// same exception type and message (the first line of the exception text).
    /// </summary>
    public bool SameAs(ScriptOutcome other)
    {
        if (Failed || other.Failed)
        {
            return Failed && other.Failed && string.Equals(FirstLine(Error!), FirstLine(other.Error!), StringComparison.Ordinal);
        }

        return Bytes.AsSpan().SequenceEqual(other.Bytes);
    }

    private static string FirstLine(string text)
    {
        var end = text.IndexOfAny(['\r', '\n']);
        return end < 0 ? text : text[..end];
    }
}

internal sealed record MigrationScripts(
    string Id,
    ScriptOutcome Up,
    ScriptOutcome Down,
    ScriptOutcome UpIdempotent,
    ScriptOutcome DownIdempotent)
{
    public MigrationScripts(string id, ScriptOutcome up, ScriptOutcome down)
        : this(id, up, down, up, down)
    {
    }

    public ScriptOutcome Get(Direction direction, ScriptKind kind) => (direction, kind) switch
    {
        (Direction.Up, ScriptKind.Default) => Up,
        (Direction.Down, ScriptKind.Default) => Down,
        (Direction.Up, ScriptKind.Idempotent) => UpIdempotent,
        _ => DownIdempotent,
    };
}

internal sealed record ScriptDifference(string MigrationId, Direction Direction, string Reason);

/// <summary>
/// Tables named by a migration's Up()/Down() operations, and how each operation uses them;
/// null when unknown.
/// </summary>
internal sealed record MigrationTables(
    IReadOnlyList<string>? Up,
    IReadOnlyList<string>? Down,
    IReadOnlyList<TableUse>? UpUses = null,
    IReadOnlyList<TableUse>? DownUses = null,
    string? UsesError = null);

/// <summary>
/// How one operation uses one table: the columns it names (null: every column) and whether it
/// names the table only as a foreign-key principal. (The harness also reports whether the
/// operation changes data; the trimmers do not need it, so it is not read.)
/// </summary>
internal sealed record TableUse(string Table, IReadOnlyList<string>? Columns, bool Principal = false);

/// <summary>Up and down scripts of every migration of one DbContext, oldest first.</summary>
internal sealed class SqlSnapshot(
    string contextType,
    IReadOnlyList<MigrationScripts> migrations,
    IReadOnlyDictionary<string, MigrationTables>? tables = null)
{
    public string ContextType { get; } = contextType;

    public IReadOnlyList<MigrationScripts> Migrations { get; } = migrations;

    /// <summary>Tables per migration id, as the harness reported them.</summary>
    public IReadOnlyDictionary<string, MigrationTables> Tables { get; } =
        tables ?? new Dictionary<string, MigrationTables>(StringComparer.Ordinal);

    public IReadOnlyList<string> Ids => Migrations.Select(m => m.Id).ToList();

    /// <summary>
    /// Compares this snapshot (the baseline) with <paramref name="other"/>: default and idempotent
    /// scripts, up and down. At most one difference is reported per migration and direction.
    /// </summary>
    public IReadOnlyList<ScriptDifference> Compare(SqlSnapshot other)
    {
        if (!Ids.SequenceEqual(other.Ids, StringComparer.Ordinal))
        {
            throw new TrimmerException(
                ExitCodes.SqlDiffers,
                "The list of migrations changed between runs. Was a migration added or removed while the tool ran?");
        }

        var differences = new List<ScriptDifference>();
        for (var i = 0; i < Migrations.Count; i++)
        {
            foreach (var direction in new[] { Direction.Up, Direction.Down })
            {
                foreach (var kind in new[] { ScriptKind.Default, ScriptKind.Idempotent })
                {
                    var expected = Migrations[i].Get(direction, kind);
                    var actual = other.Migrations[i].Get(direction, kind);
                    if (expected.SameAs(actual))
                    {
                        continue;
                    }

                    var reason = actual.Failed && !expected.Failed ? "throws"
                        : expected.Failed && !actual.Failed ? "no longer throws"
                        : expected.Failed ? "throws differently"
                        : "SQL differs";
                    if (kind == ScriptKind.Idempotent)
                    {
                        reason += " (idempotent script)";
                    }

                    differences.Add(new ScriptDifference(Migrations[i].Id, direction, reason));
                    break;
                }
            }
        }

        return differences;
    }
}
