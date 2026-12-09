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

    [Fact]
    public void Parses_compiler_errors_in_paths_with_parentheses()
    {
        const string output = """
            C:\Users\Jan (Admin)\Temp\ef-trim-1\Migrations\1_A.Designer.cs(7,9): error CS1002: ; expected [C:\Users\Jan (Admin)\Temp\ef-trim-1\App.csproj]
            """;

        var error = Assert.Single(DotnetBuild.ParseErrors(output));

        Assert.Equal(new CompilerError(@"C:\Users\Jan (Admin)\Temp\ef-trim-1\Migrations\1_A.Designer.cs", 7, "CS1002", "; expected"), error);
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
    [InlineData("""var g = System.Guid.NewGuid();""", "generates random values")]
    [InlineData("""var s = System.IO.File.ReadAllText("seed.sql");""", "reads files")]
    [InlineData("""var v = global::System.Environment.GetEnvironmentVariable("X");""", "reads the process environment")]
    [InlineData("""var r = new System.Random(1);""", "generates random values")]
    [InlineData("""var t = global::System.DateTime.Now;""", "uses the current time")]
    public void Detects_environment_dependent_code(string body, string reason) =>
        Assert.Equal(reason, Detect(body));

    [Theory]
    [InlineData("""migrationBuilder.DropTable(name: "UserFile.Archive");""")]
    [InlineData("""migrationBuilder.Sql("SELECT ActiveProvider FROM Environment");""")]
    [InlineData("""migrationBuilder.AddColumn<DateTime>(name: "CreatedAt", table: "Order");""")]
    public void Ignores_names_inside_strings(string body) =>
        Assert.Null(Detect(body));

    [Theory]
    [InlineData("""migrationBuilder.CreateTable(name: "Attachment", columns: table => new { Id = table.Column<int>(nullable: false), File = table.Column<byte[]>(nullable: true), Environment = table.Column<string>(nullable: true) });""")]
    [InlineData("""var options = new Options { Random = 1, Directory = "x" };""")]
    [InlineData("""Use(x => x.Environment, File: 1);""")]
    public void Ignores_identifiers_that_only_name_a_column_or_member(string body) =>
        Assert.Null(Detect(body));

    [Theory]
    [InlineData("""var random = new Random(1);""", "generates random values")]
    [InlineData("""var d = Directory.GetFiles(".");""", "reads the file system")]
    public void Detects_types_used_as_receivers_or_created(string body, string reason) =>
        Assert.Equal(reason, Detect(body));
}

public sealed class SourceScannerTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("ef-trim-scan-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void Files_that_are_not_valid_utf8_are_scanned_like_any_other()
    {
        // 0xE9 is "e acute" in Windows-1252 and not valid UTF-8 on its own.
        byte[] Latin1(string text) => System.Text.Encoding.Latin1.GetBytes(text);
        File.WriteAllBytes(Path.Combine(_directory, "Repository.cs"), Latin1("// caf\u00e9\nclass Repository { }\n"));
        File.WriteAllBytes(Path.Combine(_directory, "1_A.Designer.cs"), Latin1("""
            // cafe
            [DbContext(typeof(ShopContext))]
            [Migration("1_A")]
            partial class A
            {
                protected override void BuildTargetModel(ModelBuilder modelBuilder) { }
            }
            """.Replace("cafe", "caf\u00e9", StringComparison.Ordinal)));
        File.WriteAllText(Path.Combine(_directory, "2_B.Designer.cs"), """
            [DbContext(typeof(ShopContext))]
            [Migration("2_B")]
            partial class B
            {
                protected override void BuildTargetModel(ModelBuilder modelBuilder) { }
            }
            """);

        var designers = MigrationSourceScanner.Scan(_directory).Designers;

        Assert.Equal(["1_A", "2_B"], designers.Select(d => d.MigrationId));
    }

    [Fact]
    public void A_file_that_is_not_valid_utf8_is_written_back_byte_for_byte()
    {
        byte[] bytes = [.. "// caf"u8, 0xE9, .. "\r\nclass A { }\n"u8];

        var file = SourceFile.FromBytes(bytes);

        Assert.True(file.IsLatin1);
        Assert.Equal(bytes, file.ToBytes());
        Assert.Equal(bytes[..^"class A { }\n".Length], file.WithText(file.Text.Replace("class A { }\n", "", StringComparison.Ordinal)).ToBytes());
    }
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
