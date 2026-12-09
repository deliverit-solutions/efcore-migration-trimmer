using Microsoft.Data.Sqlite;
using MigrationTrimmer.Commands;
using MigrationTrimmer.Infrastructure;
using MigrationTrimmer.Sql;

namespace MigrationTrimmer.IntegrationTests;

/// <summary>
/// Real databases upgraded with scripts generated from trimmed Designer files (SQLite, in process).
/// SQL Server and PostgreSQL get the same scripts byte for byte, which TrimTests prove.
/// </summary>
public sealed class DatabaseTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Trimmed_migrations_upgrade_empty_and_part_way_databases()
    {
        var provider = Provider.Sqlite;
        await using var repository = await FixtureRepository.CreateAsync(Token);
        var trim = await repository.TrimAsync(provider, Token);
        Assert.True(trim.ExitCode == ExitCodes.Success, trim.ToString());
        await repository.CommitAllAsync("Trim designers", Token);

        var snapshot = await GenerateSqlAsync(repository, provider);
        var ids = snapshot.Ids;
        Assert.All(snapshot.Migrations, m => Assert.False(m.Up.Failed || m.Down.Failed, m.Id));

        // Empty database to the latest migration.
        await using (var empty = await OpenAsync())
        {
            foreach (var migration in snapshot.Migrations)
            {
                await ExecuteAsync(empty, migration.Up.Sql!);
            }

            Assert.Equal(ids.Count, await ScalarAsync(empty, "SELECT COUNT(*) FROM \"__EFMigrationsHistory\""));
        }

        // Part-way database with data, upgraded to the latest and rolled back to zero.
        await using var partWay = await OpenAsync();
        var stepWithCustomersAndProducts = ids.Count(id => string.CompareOrdinal(id[(id.IndexOf('_', StringComparison.Ordinal) + 1)..], "Step04") <= 0);
        foreach (var migration in snapshot.Migrations.Take(stepWithCustomersAndProducts))
        {
            await ExecuteAsync(partWay, migration.Up.Sql!);
        }

        await ExecuteAsync(partWay, """
            INSERT INTO "Customer" ("Name", "Email", "ShippingAddress_Street", "ShippingAddress_City")
            VALUES ('Ada', 'ada@example.invalid', 'Main St 1', 'Springfield'),
                   ('Grace', NULL, NULL, NULL);
            INSERT INTO "Order" ("CustomerId", "CreatedAt") VALUES (1, '2024-01-01 00:00:00');
            """);

        foreach (var migration in snapshot.Migrations.Skip(stepWithCustomersAndProducts))
        {
            await ExecuteAsync(partWay, migration.Up.Sql!);
        }

        Assert.Equal(2, await ScalarAsync(partWay, "SELECT COUNT(*) FROM \"Customer\""));
        Assert.Equal(1, await ScalarAsync(partWay, "SELECT COUNT(*) FROM \"Order\""));
        Assert.Equal(2, await ScalarAsync(partWay, "SELECT COUNT(*) FROM \"Product\"")); // Step07 deleted one seed row
        Assert.Equal("2.0", await TextAsync(partWay, "SELECT \"Price\" FROM \"Product\" WHERE \"Id\" = 1"));

        foreach (var migration in snapshot.Migrations.Reverse())
        {
            await ExecuteAsync(partWay, migration.Down.Sql!);
        }

        Assert.Equal(0, await ScalarAsync(partWay, "SELECT COUNT(*) FROM \"__EFMigrationsHistory\""));
        Assert.Equal(0, await ScalarAsync(partWay, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'Customer'"));
    }

    [Fact]
    public async Task Migrations_add_and_remove_still_work_after_trimming()
    {
        var provider = Provider.Sqlite;
        await using var repository = await FixtureRepository.CreateAsync(Token);
        var trim = await repository.TrimAsync(provider, Token);
        Assert.True(trim.ExitCode == ExitCodes.Success, trim.ToString());
        await repository.CommitAllAsync("Trim designers", Token);

        var snapshotFile = Directory.GetFiles(repository.MigrationsDirectory(provider), "*ModelSnapshot.cs").Single();
        var snapshotBefore = await File.ReadAllBytesAsync(snapshotFile, Token);
        var restore = await FixtureRepository.DotnetAsync(repository.Root, ["tool", "restore"], Token);
        Assert.True(restore.Succeeded, restore.CombinedOutput);

        // Build separately (single node) and run dotnet ef with --no-build.
        string[] efArgs =
        [
            "--project", repository.PathOf(provider.MigrationsProject),
            "--startup-project", repository.PathOf(provider.StartupProject),
            "--no-build",
        ];
        string[] build = ["build", repository.PathOf(provider.StartupProject), "-m:1", "-nologo", "-v:q"];
        Assert.True((await FixtureRepository.DotnetAsync(repository.Root, build, Token)).Succeeded);
        var add = await FixtureRepository.DotnetAsync(repository.Root, ["ef", "migrations", "add", "ExtraStep", .. efArgs], Token);
        Assert.True(add.Succeeded, add.CombinedOutput);
        Assert.Single(Directory.GetFiles(repository.MigrationsDirectory(provider), "*_ExtraStep.Designer.cs"));

        Assert.True((await FixtureRepository.DotnetAsync(repository.Root, build, Token)).Succeeded);
        var remove = await FixtureRepository.DotnetAsync(repository.Root, ["ef", "migrations", "remove", "--force", .. efArgs], Token);
        Assert.True(remove.Succeeded, remove.CombinedOutput);
        Assert.Empty(Directory.GetFiles(repository.MigrationsDirectory(provider), "*_ExtraStep*"));
        Assert.Equal(snapshotBefore, await File.ReadAllBytesAsync(snapshotFile, Token));
    }

    private static async Task<SqlSnapshot> GenerateSqlAsync(FixtureRepository repository, Provider provider)
    {
        var git = await GitRepository.DiscoverAsync(repository.Root, Token);
        var head = await git.GetHeadCommitAsync(Token);
        var options = new ProjectOptions(
            repository.PathOf(provider.MigrationsProject),
            repository.PathOf(provider.StartupProject),
            Context: null,
            new BuildSettings("Debug", Framework: null, ExtraArgs: ["-m:1"]),
            AppArgs: [],
            MainBranch: null);
        await using var workspace = await Workspace.CreateAsync(
            git,
            head,
            options,
            DotnetBuild.ResolveProjectFile(options.Project),
            DotnetBuild.ResolveProjectFile(options.StartupProject!),
            Token);
        await workspace.BuildOrThrowAsync(restore: true, Token);
        return await workspace.GenerateSqlAsync(Token);
    }

    private static async Task<SqliteConnection> OpenAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(Token);
        return connection;
    }

    private static async Task ExecuteAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(Token);
    }

    private static async Task<long> ScalarAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (long)(await command.ExecuteScalarAsync(Token))!;
    }

    private static async Task<string?> TextAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (await command.ExecuteScalarAsync(Token))?.ToString();
    }
}
