using System.Text.Json;
using System.Text.RegularExpressions;

namespace MigrationTrimmer.IntegrationTests;

/// <summary>End-to-end runs of trim, verify and restore against each provider fixture.</summary>
public sealed class TrimTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(Provider.All), MemberType = typeof(Provider))]
    public async Task Trim_keeps_sql_identical_and_restore_brings_back_the_original_files(string providerName)
    {
        var provider = Provider.Get(providerName);
        await using var repository = await FixtureRepository.CreateAsync(Token);
        var original = repository.DesignerFiles(provider).ToDictionary(f => f, File.ReadAllBytes);

        var trim = await repository.TrimAsync(provider, Token);

        Assert.True(trim.ExitCode == ExitCodes.Success, trim.ToString());
        TestContext.Current.SendDiagnosticMessage($"{provider}: {trim.Output}");

        // Files the whole-file pass had to keep are trimmed partially: the TPT hierarchy stays
        // together, and so do the entities that share the Product table.
        var partialLines = TrimReportLines.Partial().Matches(trim.Output).Select(m => m.Value).ToList();
        Assert.Contains(partialLines, l => Regex.IsMatch(l, @"\bCourierShipment\b") && Regex.IsMatch(l, @"\bPickupShipment\b")
                                           && Regex.IsMatch(l, @"\bShipment\b"));
        Assert.Contains(partialLines, l => l.Contains("Product, ProductDetail", StringComparison.Ordinal));

        // Trimming inside kept entities (plans/0003): foreign-key principals keep only their key.
        Assert.Contains(partialLines, l => Regex.IsMatch(l, @"keys only: (.*, )?Order(,|$)"));

        // Only the newest three files stay in full; on SQLite also Step01, whose whole model
        // Down(Step02) needs. More kept files mean a regression in the harness or the trimmers.
        var keptCount = TrimReportLines.KeptCount(trim.Output);
        Assert.True(keptCount == (provider == Provider.Sqlite ? 4 : 3), trim.Output);

        // Only Designer files and the manifest changed.
        var changed = (await repository.GitAsync(Token, "status", "--porcelain"))
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l[3..])
            .ToList();
        Assert.NotEmpty(changed);
        Assert.All(changed, path => Assert.True(
            path.EndsWith(".Designer.cs", StringComparison.Ordinal) || path.EndsWith("designer-trim.json", StringComparison.Ordinal),
            $"Unexpected change: {path}"));

        // The newest three Designer files are untouched.
        foreach (var file in original.Keys.TakeLast(3))
        {
            Assert.Equal(original[file], File.ReadAllBytes(file));
        }

        // Manifest entries point at the committed full versions.
        var manifestPath = Path.Combine(repository.MigrationsDirectory(provider), "designer-trim.json");
        using (var manifest = JsonDocument.Parse(File.ReadAllText(manifestPath)))
        {
            var entries = manifest.RootElement.GetProperty("files").EnumerateObject().ToList();
            var trimmedCount = original.Keys.Count(f => !original[f].AsSpan().SequenceEqual(File.ReadAllBytes(f)));
            Assert.Equal(trimmedCount, entries.Count);
        }

        // verify works on the uncommitted result and after committing it.
        var verify = await repository.VerifyAsync(provider, Token);
        Assert.True(verify.ExitCode == ExitCodes.Success, verify.ToString());
        Assert.Contains("identical SQL", verify.Output, StringComparison.Ordinal);

        await repository.CommitAllAsync("Trim designers", Token);
        verify = await FixtureRepository.RunToolAsync(Token, ["verify", .. repository.ProjectArgs(provider), "--verbose"]);
        Assert.True(verify.ExitCode == ExitCodes.Success, verify.ToString());
        Assert.Matches(@"(?m)^  \S+\.Designer\.cs  full version from [0-9a-f]{12}\r?$", verify.Output);

        // A second trim finds nothing new.
        var again = await repository.TrimAsync(provider, Token);
        Assert.True(again.ExitCode == ExitCodes.Success, again.ToString());
        Assert.Matches(@"(?m)^Trimmed\s+0 of \d+ Designer files", again.Output);

        // restore --all gives back byte-identical files and removes the manifest.
        var restore = await repository.RestoreAllAsync(provider, Token);
        Assert.True(restore.ExitCode == ExitCodes.Success, restore.ToString());
        foreach (var (file, bytes) in original)
        {
            Assert.Equal(bytes, File.ReadAllBytes(file));
        }

        Assert.False(File.Exists(manifestPath));
    }

    [Fact]
    public async Task Dry_run_changes_nothing()
    {
        await using var repository = await FixtureRepository.CreateAsync(Token);

        // Without --verbose: steps and statistics, no file list.
        var trim = await FixtureRepository.RunToolAsync(Token, ["trim", .. repository.ProjectArgs(Provider.Sqlite), "--dry-run"]);

        Assert.True(trim.ExitCode == ExitCodes.Success, trim.ToString());
        Assert.Contains("Generating baseline SQL, twice to check it is deterministic...", trim.Output, StringComparison.Ordinal);
        Assert.Matches(@"(?m)^Would trim\s+\d+ of 41 Designer files · \d+ whole, \d+ partial$", trim.Output);
        Assert.Matches(@"(?m)^Kept\s+4 in full · 3 newest \(--keep-last\), 1 needed for SQL$", trim.Output);
        Assert.Matches(@"(?m)^Dry run\s+no files were changed$", trim.Output);
        Assert.Contains("--verbose lists every file and why", trim.Output, StringComparison.Ordinal);
        Assert.Empty(TrimReportLines.Whole().Matches(trim.Output));
        Assert.DoesNotContain("Kept in full (", trim.Output, StringComparison.Ordinal);
        Assert.Equal(string.Empty, await repository.GitAsync(Token, "status", "--porcelain"));
        Assert.Equal(string.Empty, await repository.GitAsync(Token, "worktree", "list", "--porcelain").ContinueWith(
            t => string.Join('\n', t.Result.Split('\n').Where(l => l.StartsWith("worktree ", StringComparison.Ordinal)).Skip(1)),
            TaskScheduler.Default));
    }

    [Fact]
    public async Task Uncommitted_changes_are_a_precondition_error()
    {
        await using var repository = await FixtureRepository.CreateAsync(Token);
        var designer = repository.DesignerFiles(Provider.Sqlite)[0];
        await File.AppendAllTextAsync(designer, "// local edit\n", Token);

        var trim = await repository.TrimAsync(Provider.Sqlite, Token);

        Assert.Equal(ExitCodes.UsageOrPrecondition, trim.ExitCode);
        Assert.Contains("uncommitted changes", trim.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_upstream_of_the_current_branch_is_the_default_main_branch()
    {
        // A development branch with an upstream; no main, no master, and a stale origin/HEAD.
        await using var repository = await FixtureRepository.CreateAsync(Token);
        await repository.GitAsync(Token, "branch", "-m", "main", "TEST");
        await repository.GitAsync(Token, "remote", "add", "origin", repository.Root);
        await repository.GitAsync(Token, "update-ref", "refs/remotes/origin/TEST", "HEAD");
        await repository.GitAsync(Token, "branch", "--set-upstream-to=origin/TEST");
        await repository.GitAsync(Token, "symbolic-ref", "refs/remotes/origin/HEAD", "refs/remotes/origin/master");

        var trim = await repository.TrimAsync(Provider.Sqlite, Token, "--dry-run");

        Assert.True(trim.ExitCode == ExitCodes.Success, trim.ToString());
        Assert.Contains("Full versions must be on origin/TEST.", trim.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("full version is not on", trim.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_stale_origin_head_is_a_precondition_error()
    {
        await using var repository = await FixtureRepository.CreateAsync(Token);
        await repository.GitAsync(Token, "symbolic-ref", "refs/remotes/origin/HEAD", "refs/remotes/origin/master");

        var trim = await repository.TrimAsync(Provider.Sqlite, Token, "--dry-run");

        Assert.True(trim.ExitCode == ExitCodes.UsageOrPrecondition, trim.ToString());
        Assert.Contains("The current branch 'main' has no upstream", trim.Error, StringComparison.Ordinal);
        Assert.Contains("origin/HEAD points to 'origin/master', which does not exist", trim.Error, StringComparison.Ordinal);
        Assert.DoesNotContain("Building in a temporary worktree", trim.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Excluded_migrations_and_keep_last_are_respected()
    {
        await using var repository = await FixtureRepository.CreateAsync(Token);
        var designers = repository.DesignerFiles(Provider.Sqlite);
        var first = Path.GetFileName(designers[0]).Split('.')[0];

        var trim = await repository.TrimAsync(Provider.Sqlite, Token, "--keep-last", "5", "--exclude", "Step01", "--dry-run", "--no-partial");

        Assert.True(trim.ExitCode == ExitCodes.Success, trim.ToString());
        Assert.Empty(TrimReportLines.Partial().Matches(trim.Output));
        Assert.Contains($"{first}  excluded (--exclude)", trim.Output, StringComparison.Ordinal);
        Assert.Equal(5, trim.Output.Split('\n').Count(l => l.Contains("newest 5 (--keep-last)", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Files_with_two_migrations_and_migrations_that_throw_are_kept()
    {
        var provider = Provider.Sqlite;
        await using var repository = await FixtureRepository.CreateAsync(Token);
        var designers = repository.DesignerFiles(provider);
        string Id(int step) => FixtureRepository.MigrationId(designers[step - 1]);

        // Move Step02's Designer class into Step01's Designer file (same file-scoped namespace).
        var step02 = await File.ReadAllLinesAsync(designers[1], Token);
        var classPart = step02.SkipWhile(l => !l.StartsWith("namespace ", StringComparison.Ordinal)).Skip(1);
        await File.AppendAllLinesAsync(designers[0], classPart, Token);
        File.Delete(designers[1]);

        // Make Step06's Down() throw while scripts are generated.
        await repository.InsertIntoAsync(provider, "Step06", "Down",
            "if (migrationBuilder is not null) { throw new System.InvalidOperationException(\"fixture: down is not supported\"); }", Token);
        await repository.CommitAllAsync("Two migrations in one file, throwing Down", Token);

        var trim = await repository.TrimAsync(provider, Token, "--dry-run");

        Assert.True(trim.ExitCode == ExitCodes.Success, trim.ToString());
        Assert.Contains($"{Id(1)}  {Path.GetFileName(designers[0])} holds more than one migration", trim.Output, StringComparison.Ordinal);
        Assert.Contains($"{Id(2)}  {Path.GetFileName(designers[0])} holds more than one migration", trim.Output, StringComparison.Ordinal);
        Assert.Contains($"{Id(5)}  baseline down() of {Id(6)} throws", trim.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Verify_detects_a_trimmed_file_that_changes_sql()
    {
        var provider = Provider.SqlServer;
        await using var repository = await FixtureRepository.CreateAsync(Token);
        var trim = await repository.TrimAsync(provider, Token, "--no-partial");
        Assert.True(trim.ExitCode == ExitCodes.Success, trim.ToString());

        // Hand-trim a file that trim kept in full because its model is needed (Step04: AlterColumn on an indexed column).
        var step04 = repository.DesignerFiles(provider).Single(f => f.EndsWith("_Step04.Designer.cs", StringComparison.Ordinal));
        var manifestPath = Path.Combine(repository.MigrationsDirectory(provider), "designer-trim.json");
        Assert.DoesNotContain(Path.GetFileName(step04), File.ReadAllText(manifestPath), StringComparison.Ordinal);
        await repository.ListInManifestAsync(manifestPath, step04, Token);
        var trimmed = Designers.DesignerRewriter.Trim(Designers.SourceFile.Read(step04).Text).Text;
        Designers.SourceFile.Read(step04).WithText(trimmed).Write(step04);

        var verify = await repository.VerifyAsync(provider, Token);

        Assert.True(verify.ExitCode == ExitCodes.SqlDiffers, verify.ToString());
        Assert.Contains("_Step04 up: SQL differs", verify.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unstable_sql_of_a_migration_that_reads_the_environment_is_left_out()
    {
        var provider = Provider.SqlServer;
        await using var repository = await FixtureRepository.CreateAsync(Token);
        var designers = repository.DesignerFiles(provider);
        string Id(int step) => FixtureRepository.MigrationId(designers[step - 1]);
        await repository.InsertIntoAsync(provider, "Step10", "Up", "migrationBuilder.Sql(\"-- run \" + Guid.NewGuid().ToString());", Token);
        await repository.CommitAllAsync("Step10 writes a random value into its SQL", Token);

        var trim = await repository.TrimAsync(provider, Token);

        Assert.True(trim.ExitCode == ExitCodes.Success, trim.ToString());
        Assert.Contains($"{Id(10)} up() generates different SQL on each run (Up() generates random values)", trim.Output, StringComparison.Ordinal);
        Assert.Contains($"{Id(10)}  environment-dependent: Up() generates random values", trim.Output, StringComparison.Ordinal);
        Assert.Contains($"{Id(9)}  environment-dependent next migration ({Id(10)})", trim.Output, StringComparison.Ordinal);

        var verify = await repository.VerifyAsync(provider, Token);

        Assert.True(verify.ExitCode == ExitCodes.Success, verify.ToString());
        Assert.Contains("Left out 1 script(s) of migrations that read the environment", verify.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unstable_sql_the_scanner_cannot_explain_stops_the_run()
    {
        var provider = Provider.SqlServer;
        await using var repository = await FixtureRepository.CreateAsync(Token);
        await repository.InsertIntoAsync(provider, "Step10", "Up",
            "migrationBuilder.Sql(\"-- run \" + System.Diagnostics.Stopwatch.GetTimestamp().ToString(System.Globalization.CultureInfo.InvariantCulture));", Token);
        await repository.CommitAllAsync("Step10 writes a timestamp into its SQL", Token);

        var trim = await repository.TrimAsync(provider, Token, "--dry-run");

        Assert.True(trim.ExitCode == ExitCodes.UsageOrPrecondition, trim.ToString());
        Assert.Contains("Generated SQL is not deterministic", trim.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Files_listed_in_any_manifest_under_the_project_are_not_trimmed_again()
    {
        var provider = Provider.SqlServer;
        await using var repository = await FixtureRepository.CreateAsync(Token);
        var first = await repository.TrimAsync(provider, Token, "--dry-run");
        Assert.True(first.ExitCode == ExitCodes.Success, first.ToString());
        var id = TrimReportLines.Whole().Match(first.Output).Groups[1].Value;
        Assert.False(string.IsNullOrEmpty(id), first.ToString());

        // A manifest one directory above the Designer files, as an earlier run with another
        // layout would have written it, lists that file.
        var designer = repository.DesignerFiles(provider).Single(f => FixtureRepository.MigrationId(f) == id);
        await repository.ListInManifestAsync(
            Path.Combine(repository.PathOf(provider.MigrationsProject), Manifest.TrimManifest.FileName), designer, Token);
        await repository.CommitAllAsync("Manifest above the Designer files", Token);

        // --exclude matches it too: an already trimmed file is still reported in neither list.
        var second = await repository.TrimAsync(provider, Token, "--dry-run", "--exclude", id);

        Assert.True(second.ExitCode == ExitCodes.Success, second.ToString());
        Assert.DoesNotContain($"  {id}  ", second.Output, StringComparison.Ordinal);
    }
}
