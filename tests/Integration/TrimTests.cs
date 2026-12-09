using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MigrationTrimmer.IntegrationTests;

/// <summary>End-to-end runs of trim, verify and restore against each provider fixture.</summary>
public sealed partial class TrimTests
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
        var partialLines = trim.Output.Split('\n').Where(l => l.Contains("(partial: keeps", StringComparison.Ordinal)).ToList();
        Assert.Contains(partialLines, l => l.Contains("Shop.CourierShipment", StringComparison.Ordinal)
                                           && l.Contains("Shop.PickupShipment", StringComparison.Ordinal)
                                           && l.Contains("Shop.Shipment", StringComparison.Ordinal));
        Assert.Contains(partialLines, l => l.Contains("Shop.Product, Shop.ProductDetail", StringComparison.Ordinal));

        // Trimming inside kept entities (plans/0003): foreign-key principals keep only their key.
        Assert.Contains(partialLines, l => l.Contains("keys only: Shop.Order", StringComparison.Ordinal));

        // Only the newest three files stay in full; on SQLite also Step01, whose whole model
        // Down(Step02) needs. More kept files mean a regression in the harness or the trimmers.
        var keptCount = KeptCount().Match(trim.Output) is { Success: true } kept
            ? int.Parse(kept.Groups[1].Value, CultureInfo.InvariantCulture)
            : 0;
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
        verify = await repository.VerifyAsync(provider, Token);
        Assert.True(verify.ExitCode == ExitCodes.Success, verify.ToString());

        // A second trim finds nothing new.
        var again = await repository.TrimAsync(provider, Token);
        Assert.True(again.ExitCode == ExitCodes.Success, again.ToString());
        Assert.Contains("Trimmed 0 Designer file(s)", again.Output, StringComparison.Ordinal);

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

        var trim = await repository.TrimAsync(Provider.Sqlite, Token, "--dry-run");

        Assert.True(trim.ExitCode == ExitCodes.Success, trim.ToString());
        Assert.Contains("Would trim", trim.Output, StringComparison.Ordinal);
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
    public async Task Excluded_migrations_and_keep_last_are_respected()
    {
        await using var repository = await FixtureRepository.CreateAsync(Token);
        var designers = repository.DesignerFiles(Provider.Sqlite);
        var first = Path.GetFileName(designers[0]).Split('.')[0];

        var trim = await repository.TrimAsync(Provider.Sqlite, Token, "--keep-last", "5", "--exclude", "Step01", "--dry-run", "--no-partial");

        Assert.True(trim.ExitCode == ExitCodes.Success, trim.ToString());
        Assert.DoesNotContain("(partial:", trim.Output, StringComparison.Ordinal);
        Assert.Contains($"{first}  excluded (--exclude)", trim.Output, StringComparison.Ordinal);
        Assert.Equal(5, trim.Output.Split('\n').Count(l => l.Contains("newest 5 (--keep-last)", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Files_with_two_migrations_and_migrations_that_throw_are_kept()
    {
        var provider = Provider.Sqlite;
        await using var repository = await FixtureRepository.CreateAsync(Token);
        var designers = repository.DesignerFiles(provider);
        string Id(int step) => Path.GetFileName(designers[step - 1]).Split('.')[0];

        // Move Step02's Designer class into Step01's Designer file (same file-scoped namespace).
        var step02 = await File.ReadAllLinesAsync(designers[1], Token);
        var classPart = step02.SkipWhile(l => !l.StartsWith("namespace ", StringComparison.Ordinal)).Skip(1);
        await File.AppendAllLinesAsync(designers[0], classPart, Token);
        File.Delete(designers[1]);

        // Make Step06's Down() throw while scripts are generated.
        var step06 = Directory.GetFiles(repository.MigrationsDirectory(provider), "*_Step06.cs").Single();
        var code = await File.ReadAllTextAsync(step06, Token);
        var body = code.IndexOf('{', code.IndexOf("void Down(MigrationBuilder migrationBuilder)", StringComparison.Ordinal)) + 1;
        Assert.True(body > 0, "Down() not found");
        code = code.Insert(body, "\n        if (migrationBuilder is not null) { throw new System.InvalidOperationException(\"fixture: down is not supported\"); }\n");
        await File.WriteAllTextAsync(step06, code, Token);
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
        var commit = (await repository.GitAsync(Token, "log", "-1", "--format=%H", "--", step04)).Trim();
        var relative = Path.GetRelativePath(repository.Root, step04).Replace('\\', '/');
        var git = await Infrastructure.GitRepository.DiscoverAsync(repository.Root, Token);
        var blob = await git.GetBlobSha256Async(commit, relative, Token);
        var manifest = Manifest.TrimManifest.Load(manifestPath);
        manifest.Set(Path.GetFileName(step04), new Manifest.ManifestEntry(commit, blob));
        manifest.Save();
        var trimmed = Designers.DesignerRewriter.Trim(Designers.SourceFile.Read(step04).Text).Text;
        Designers.SourceFile.Read(step04).WithText(trimmed).Write(step04);

        var verify = await repository.VerifyAsync(provider, Token);

        Assert.True(verify.ExitCode == ExitCodes.SqlDiffers, verify.ToString());
        Assert.Contains("_Step04 up: SQL differs", verify.Error, StringComparison.Ordinal);
    }

    [GeneratedRegex(@"^Kept (\d+):", RegexOptions.Multiline)]
    private static partial Regex KeptCount();
}
