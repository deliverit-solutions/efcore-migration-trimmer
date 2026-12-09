using MigrationTrimmer.Sql;

namespace MigrationTrimmer.Designers;

/// <summary>What the operations of Up(N) and Down(N+1) need from one table of model N.</summary>
/// <param name="Columns">Column names the operations name; null when they need every column.</param>
/// <param name="Data">True when an operation inserts, updates or deletes rows of the table.</param>
/// <param name="PrincipalOnly">True when the operations name the table only as a foreign-key principal.</param>
internal sealed record TableNeed(IReadOnlySet<string>? Columns, bool Data, bool PrincipalOnly);

/// <summary>What the SQL generated with one Designer file's model can need, per table.</summary>
internal sealed class ModelNeeds
{
    public ModelNeeds(IEnumerable<TableUse> uses)
    {
        var tables = new Dictionary<string, TableNeed>(StringComparer.Ordinal);
        foreach (var group in uses.GroupBy(u => u.Table, StringComparer.Ordinal))
        {
            HashSet<string>? columns = new(StringComparer.Ordinal);
            foreach (var use in group)
            {
                if (use.Columns is null)
                {
                    columns = null;
                    break;
                }

                columns.UnionWith(use.Columns);
            }

            tables[group.Key] = new TableNeed(columns, group.Any(u => u.Data), group.All(u => u.Principal));
        }

        Tables = tables;
    }

    public IReadOnlyDictionary<string, TableNeed> Tables { get; }
}
