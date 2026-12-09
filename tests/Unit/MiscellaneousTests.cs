using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MigrationTrimmer.Designers;
using MigrationTrimmer.Infrastructure;
using MigrationTrimmer.Sql;

namespace MigrationTrimmer.UnitTests;

public sealed class SnapshotTests
{
    private static ScriptOutcome Outcome(string? sql) =>
        sql is null ? ScriptOutcome.FromError("System.InvalidOperationException: boom\n   at X") : ScriptOutcome.FromSql(sql);

    private static SqlSnapshot Snapshot(params (string Id, string? Up, string? Down)[] migrations) =>
        new("Shop.ShopContext", migrations
            .Select(m => new MigrationScripts(m.Id, Outcome(m.Up), Outcome(m.Down)))
            .ToList());

    [Fact]
    public void Identical_snapshots_have_no_differences() =>
        Assert.Empty(Snapshot(("1_A", "up", "down")).Compare(Snapshot(("1_A", "up", "down"))));

    [Fact]
    public void Comparison_is_byte_for_byte()
    {
        var differences = Snapshot(("1_A", "up", "down")).Compare(Snapshot(("1_A", "up ", "down")));

        Assert.Equal([new ScriptDifference("1_A", Direction.Up, "SQL differs")], differences);
    }

    [Fact]
    public void The_same_failure_is_equal()
    {
        Assert.Empty(Snapshot(("1_A", null, "down")).Compare(Snapshot(("1_A", null, "down"))));
    }

    [Fact]
    public void A_different_failure_differs()
    {
        var baseline = Snapshot(("1_A", null, "down"));
        var other = new SqlSnapshot("Shop.ShopContext",
            [new MigrationScripts("1_A", ScriptOutcome.FromError("System.ArgumentException: other"), ScriptOutcome.FromSql("down"))]);

        Assert.Equal([new ScriptDifference("1_A", Direction.Up, "throws differently")], baseline.Compare(other));
    }

    [Fact]
    public void A_failure_never_equals_a_script()
    {
        Assert.Equal(
            [new ScriptDifference("1_A", Direction.Up, "throws")],
            Snapshot(("1_A", "up", "down")).Compare(Snapshot(("1_A", null, "down"))));
    }

    [Fact]
    public void Idempotent_scripts_are_compared_too()
    {
        var up = ScriptOutcome.FromSql("up");
        var down = ScriptOutcome.FromSql("down");
        var baseline = new SqlSnapshot("C", [new MigrationScripts("1_A", up, down, ScriptOutcome.FromSql("IF 1"), down)]);
        var other = new SqlSnapshot("C", [new MigrationScripts("1_A", up, down, ScriptOutcome.FromSql("IF 2"), down)]);

        Assert.Equal(
            [new ScriptDifference("1_A", Direction.Up, "SQL differs (idempotent script)")],
            baseline.Compare(other));
    }

    [Fact]
    public void A_different_list_of_migrations_is_an_error() =>
        Assert.Throws<TrimmerException>(() => Snapshot(("1_A", "u", "d")).Compare(Snapshot(("2_B", "u", "d"))));
}

public sealed class SourceFileTests
{
    [Fact]
    public void Keeps_the_byte_order_mark()
    {
        byte[] bytes = [0xEF, 0xBB, 0xBF, (byte)'a', (byte)'\r', (byte)'\n'];

        var file = SourceFile.FromBytes(bytes);

        Assert.True(file.HasBom);
        Assert.Equal("a\r\n", file.Text);
        Assert.Equal(bytes, file.ToBytes());
    }

    [Fact]
    public void Does_not_add_a_byte_order_mark()
    {
        byte[] bytes = [(byte)'a'];

        Assert.Equal(bytes, SourceFile.FromBytes(bytes).ToBytes());
    }
}

public sealed class BuildOutputTests
{
    [Theory]
    [InlineData("-p:RuntimeIdentifier=linux-x64", true)]
    [InlineData("/p:Flag=true", true)]
    [InlineData("--property:Flag=true", true)]
    [InlineData("-m:1", false)]
    [InlineData("--no-incremental", false)]
    public void Recognizes_property_arguments(string argument, bool expected) =>
        Assert.Equal(expected, DotnetBuild.IsPropertyArgument(argument));

    [Fact]
    public void Parses_compiler_errors()
    {
        const string output = """
            /repo/Migrations/1_A.Designer.cs(12,5): error CS1002: ; expected [/repo/App.csproj]
            /repo/Migrations/1_A.Designer.cs(12,5): error CS1002: ; expected [/repo/App.csproj]
            C:\repo\Migrations\2_B.Designer.cs(3,1): error CS0246: The type 'X' could not be found [C:\repo\App.csproj]
            /repo/Program.cs(1,1): warning CS0168: unused
            """;

        var errors = DotnetBuild.ParseErrors(output);

        Assert.Equal(2, errors.Count);
        Assert.Equal(new CompilerError("/repo/Migrations/1_A.Designer.cs", 12, "CS1002", "; expected"), errors[0]);
        Assert.Equal(@"C:\repo\Migrations\2_B.Designer.cs", errors[1].File);
    }
}

public sealed class EnvironmentDependencyTests
{
    private static string? Detect(string upBody)
    {
        var code = $$"""
            class M : Migration
            {
                protected override void Up(MigrationBuilder migrationBuilder)
                {
                    {{upBody}}
                }
            }
            """;
        var method = CSharpSyntaxTree.ParseText(code).GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single();
        return MigrationSourceScanner.FindEnvironmentDependency(method.Body!);
    }

    [Theory]
    [InlineData("""if (migrationBuilder.ActiveProvider == "x") { }""", "reads ActiveProvider")]
    [InlineData("""var v = Environment.GetEnvironmentVariable("X");""", "reads the process environment")]
    [InlineData("""var t = DateTime.UtcNow;""", "uses the current time")]
    [InlineData("""var s = File.ReadAllText("seed.sql");""", "reads files")]
    public void Detects_environment_dependent_code(string body, string reason) =>
        Assert.Equal(reason, Detect(body));

    [Theory]
    [InlineData("""migrationBuilder.DropTable(name: "UserFile.Archive");""")]
    [InlineData("""migrationBuilder.Sql("SELECT ActiveProvider FROM Environment");""")]
    [InlineData("""migrationBuilder.AddColumn<DateTime>(name: "CreatedAt", table: "Order");""")]
    public void Ignores_names_inside_strings(string body) =>
        Assert.Null(Detect(body));
}

public sealed class CommandLineTests
{
    private static async Task<(int ExitCode, string Error)> RunAsync(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = await TrimmerApp.RunAsync(args, output, error, TestContext.Current.CancellationToken);
        return (code, error.ToString());
    }

    [Fact]
    public async Task Missing_command_is_a_usage_error()
    {
        var (code, _) = await RunAsync();

        Assert.Equal(ExitCodes.UsageOrPrecondition, code);
    }

    [Fact]
    public async Task Unknown_option_is_a_usage_error()
    {
        var (code, error) = await RunAsync("trim", "--project", ".", "--bogus");

        Assert.Equal(ExitCodes.UsageOrPrecondition, code);
        Assert.Contains("--bogus", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Keep_last_below_two_is_rejected()
    {
        var (code, error) = await RunAsync("trim", "--project", ".", "--keep-last", "1");

        Assert.Equal(ExitCodes.UsageOrPrecondition, code);
        Assert.Contains("--keep-last", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Restore_needs_migration_or_all()
    {
        var (code, error) = await RunAsync("restore", "--project", ".");

        Assert.Equal(ExitCodes.UsageOrPrecondition, code);
        Assert.Contains("--all", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Help_succeeds()
    {
        var (code, _) = await RunAsync("--help");

        Assert.Equal(ExitCodes.Success, code);
    }
}
