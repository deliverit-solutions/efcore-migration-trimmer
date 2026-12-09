using MigrationTrimmer.Commands;
using MigrationTrimmer.Sql;

namespace MigrationTrimmer.UnitTests;

public sealed class PlanningTests
{
    private static readonly string[] Ids = ["1_A", "2_B", "3_C", "4_D"];

    [Fact]
    public void Up_difference_restores_the_same_migration()
    {
        var result = RestorePlanner.FilesToRestore(
            [new ScriptDifference("2_B", Direction.Up, "SQL differs")],
            Ids,
            new HashSet<string> { "1_A", "2_B" });

        Assert.Equal(["2_B"], result.Keys);
        Assert.Equal("up() SQL differs", result["2_B"]);
    }

    [Fact]
    public void Down_difference_restores_the_previous_migration()
    {
        var result = RestorePlanner.FilesToRestore(
            [new ScriptDifference("3_C", Direction.Down, "throws")],
            Ids,
            new HashSet<string> { "1_A", "2_B" });

        Assert.Equal(["2_B"], result.Keys);
    }

    [Fact]
    public void Down_of_the_first_migration_restores_nothing()
    {
        var result = RestorePlanner.FilesToRestore(
            [new ScriptDifference("1_A", Direction.Down, "SQL differs")],
            Ids,
            new HashSet<string> { "1_A" });

        Assert.Empty(result);
    }

    [Fact]
    public void Untrimmed_files_are_not_restored()
    {
        var result = RestorePlanner.FilesToRestore(
            [new ScriptDifference("2_B", Direction.Up, "SQL differs")],
            Ids,
            new HashSet<string> { "1_A" });

        Assert.Empty(result);
    }

    [Theory]
    [InlineData("20240101120000_AddOrders", "20240101120000_AddOrders", true)]
    [InlineData("20240101120000_AddOrders", "AddOrders", true)]
    [InlineData("20240101120000_AddOrders", "20240101120000", true)]
    [InlineData("20240101120000_AddOrders", "Orders", false)]
    [InlineData("20240101120000_AddOrders", "2024", false)]
    public void Matches_migrations_by_id_name_or_timestamp(string id, string value, bool expected) =>
        Assert.Equal(expected, TrimCommand.MatchesMigration(id, value));

    [Theory]
    [InlineData("Migrations/20240101120000_AddOrders.Designer.cs", "AddOrders", true)]
    [InlineData("20240101120000_AddOrders.Designer.cs", "20240101120000_AddOrders.Designer.cs", true)]
    [InlineData("20240101120000_AddOrders.Designer.cs", "AddOrder", false)]
    public void Restore_matches_manifest_keys(string key, string value, bool expected) =>
        Assert.Equal(expected, RestoreCommand.KeyMatches(key, value));

    [Theory]
    [InlineData("ShopContext", "Shop.ShopContext", true)]
    [InlineData("Shop.ShopContext", "Shop.ShopContext", true)]
    [InlineData("global::Shop.ShopContext", "Shop.ShopContext", true)]
    [InlineData("ShopContext", "Shop.OtherShopContext", false)]
    public void Matches_context_names(string attribute, string fullName, bool expected) =>
        Assert.Equal(expected, TrimCommand.ContextMatches(attribute, fullName));

    [Fact]
    public void Finds_the_common_directory()
    {
        var root = Path.Combine(Path.GetTempPath(), "repo");
        var common = TrimCommand.CommonDirectory(
        [
            Path.Combine(root, "Migrations", "A.Designer.cs"),
            Path.Combine(root, "Migrations", "2024", "B.Designer.cs"),
        ]);

        Assert.Equal(Path.Combine(root, "Migrations"), common);
    }
}
