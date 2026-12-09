using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationTrimmer.IntegrationTests;

/// <summary>
/// Every concrete MigrationOperation in EF Core Relational must be exercised by a fixture, or be
/// listed in <see cref="NotYetCovered"/>. A new EF Core version that adds an operation fails this
/// test until a fixture covers it (use /add-fixture). Covering a listed operation also fails it,
/// so the list only shrinks.
/// </summary>
public sealed partial class OperationCoverageTests
{
    // Backlog: operations no fixture produces yet. Empty: every operation has a fixture case.
    private static readonly string[] NotYetCovered = [];

    [Fact]
    public void Every_migration_operation_has_a_fixture_case()
    {
        var operations = typeof(MigrationOperation).Assembly.GetTypes()
            .Where(t => t is { IsAbstract: false, IsPublic: true } && t.IsSubclassOf(typeof(MigrationOperation)))
            .Select(t => t.Name.EndsWith("Operation", StringComparison.Ordinal) ? t.Name[..^"Operation".Length] : t.Name)
            .ToHashSet(StringComparer.Ordinal);

        var covered = CoveredOperations();
        var missing = operations.Except(covered).Except(NotYetCovered).Order(StringComparer.Ordinal).ToList();
        var nowCovered = NotYetCovered.Intersect(covered).Order(StringComparer.Ordinal).ToList();
        var unknown = NotYetCovered.Except(operations).Order(StringComparer.Ordinal).ToList();

        Assert.True(missing.Count == 0, "No fixture covers: " + string.Join(", ", missing) + ". Add one with /add-fixture.");
        Assert.True(nowCovered.Count == 0, "Covered now, remove from NotYetCovered: " + string.Join(", ", nowCovered));
        Assert.True(unknown.Count == 0, "Not an EF Core operation, remove from NotYetCovered: " + string.Join(", ", unknown));
    }

    /// <summary>Operations the committed fixture migrations call, across all providers.</summary>
    private static HashSet<string> CoveredOperations()
    {
        var covered = new HashSet<string>(StringComparer.Ordinal);
        var files = Directory.GetFiles(FixtureRepository.SourceDirectory, "*.cs", SearchOption.AllDirectories)
            .Where(f => f.Contains($"{Path.DirectorySeparatorChar}Migrations{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !f.EndsWith(".Designer.cs", StringComparison.Ordinal)
                        && !f.EndsWith("ModelSnapshot.cs", StringComparison.Ordinal));
        foreach (var file in files)
        {
            var code = File.ReadAllText(file);
            foreach (Match match in BuilderCall().Matches(code))
            {
                covered.Add(match.Groups["name"].Value);
            }

            // Constraints declared inside CreateTable.
            foreach (Match match in TableCall().Matches(code))
            {
                covered.Add(match.Groups["name"].Value switch
                {
                    "PrimaryKey" => "AddPrimaryKey",
                    "ForeignKey" => "AddForeignKey",
                    "UniqueConstraint" => "AddUniqueConstraint",
                    "CheckConstraint" => "AddCheckConstraint",
                    var other => other,
                });
            }
        }

        // EnsureSchema is emitted as migrationBuilder.EnsureSchema; Sql as migrationBuilder.Sql.
        return covered;
    }

    [GeneratedRegex(@"migrationBuilder\s*\.\s*(?<name>[A-Z]\w*)\s*(<[^>]*>)?\s*\(")]
    private static partial Regex BuilderCall();

    [GeneratedRegex(@"\btable\s*\.\s*(?<name>PrimaryKey|ForeignKey|UniqueConstraint|CheckConstraint)\s*\(")]
    private static partial Regex TableCall();
}
