using System.Reflection;
using MigrationTrimmer.Infrastructure;

namespace MigrationTrimmer.IntegrationTests;

/// <summary>A provider fixture: the migrations project and the startup project.</summary>
public sealed record Provider(string Name, string MigrationsProject, string StartupProject)
{
    public static readonly Provider Sqlite = new("Sqlite", "Shop.Sqlite.Data", "Shop.Sqlite.App");
    public static readonly Provider SqlServer = new("SqlServer", "Shop.SqlServer", "Shop.SqlServer");
    public static readonly Provider Npgsql = new("Npgsql", "Shop.Npgsql", "Shop.Npgsql");

    public static TheoryData<string> All => [Sqlite.Name, SqlServer.Name, Npgsql.Name];

    public static Provider Get(string name) =>
        new[] { Sqlite, SqlServer, Npgsql }.Single(p => p.Name == name);

    public override string ToString() => Name;
}

public sealed record ToolResult(int ExitCode, string Output, string Error)
{
    public override string ToString() => $"exit {ExitCode}\n--- stdout\n{Output}\n--- stderr\n{Error}";
}

/// <summary>
/// A temporary git repository holding a copy of tests/Integration/Fixtures, committed on main.
/// </summary>
public sealed class FixtureRepository : IAsyncDisposable
{
    private FixtureRepository(string root)
    {
        Root = root;
    }

    public string Root { get; }

    public static string SourceDirectory =>
        typeof(FixtureRepository).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(a => a.Key == "FixturesDirectory").Value!;

    public static async Task<FixtureRepository> CreateAsync(CancellationToken cancellationToken)
    {
        var root = Path.Combine(Path.GetTempPath(), "ef-trim-it-" + Guid.NewGuid().ToString("N")[..12]);
        CopyDirectory(SourceDirectory, root);
        await File.WriteAllTextAsync(Path.Combine(root, ".gitignore"), "bin/\nobj/\n*.db\n", cancellationToken);

        var repository = new FixtureRepository(root);
        await repository.GitAsync(cancellationToken, "init", "--quiet", "--initial-branch=main");
        await repository.GitAsync(cancellationToken, "config", "user.name", "Fixture");
        await repository.GitAsync(cancellationToken, "config", "user.email", "fixture@example.invalid");
        await repository.GitAsync(cancellationToken, "config", "commit.gpgsign", "false");
        await repository.GitAsync(cancellationToken, "config", "core.autocrlf", "false");
        await repository.CommitAllAsync("Fixture", cancellationToken);
        return repository;
    }

    public string PathOf(string relative) => Path.Combine(Root, relative);

    public string MigrationsDirectory(Provider provider) => PathOf(Path.Combine(provider.MigrationsProject, "Migrations"));

    public IReadOnlyList<string> DesignerFiles(Provider provider) =>
        Directory.GetFiles(MigrationsDirectory(provider), "*.Designer.cs").Order(StringComparer.Ordinal).ToList();

    public static async Task<ToolResult> RunToolAsync(CancellationToken cancellationToken, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = await TrimmerApp.RunAsync(args, output, error, cancellationToken);
        return new ToolResult(code, output.ToString(), error.ToString());
    }

    public Task<ToolResult> TrimAsync(Provider provider, CancellationToken cancellationToken, params string[] extra) =>
        RunToolAsync(cancellationToken, ["trim", .. ProjectArgs(provider), .. extra]);

    public Task<ToolResult> VerifyAsync(Provider provider, CancellationToken cancellationToken) =>
        RunToolAsync(cancellationToken, ["verify", .. ProjectArgs(provider)]);

    public Task<ToolResult> RestoreAllAsync(Provider provider, CancellationToken cancellationToken) =>
        RunToolAsync(cancellationToken, "restore", "--project", PathOf(provider.MigrationsProject), "--all");

    // Single-node builds: predictable in CI and in sandboxes that block MSBuild's node sockets.
    public string[] ProjectArgs(Provider provider) =>
        ["--project", PathOf(provider.MigrationsProject), "--startup-project", PathOf(provider.StartupProject), "--build-arg=-m:1"];

    public async Task CommitAllAsync(string message, CancellationToken cancellationToken)
    {
        await GitAsync(cancellationToken, "add", "-A");
        await GitAsync(cancellationToken, "commit", "--quiet", "--allow-empty", "-m", message);
    }

    public async Task<string> GitAsync(CancellationToken cancellationToken, params string[] args)
    {
        var result = await ProcessRunner.RunAsync("git", args, Root, cancellationToken);
        Assert.True(result.Succeeded, $"git {string.Join(' ', args)} failed: {result.CombinedOutput}");
        return result.StandardOutput;
    }

    internal static async Task<ProcessResult> DotnetAsync(
        string workingDirectory, IReadOnlyList<string> args, CancellationToken cancellationToken) =>
        await ProcessRunner.RunAsync("dotnet", args, workingDirectory, cancellationToken);

    public async ValueTask DisposeAsync()
    {
        await ProcessRunner.RunAsync("git", ["worktree", "prune"], Root, CancellationToken.None);
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
            // Leave it for the OS temp cleanup.
        }
        catch (UnauthorizedAccessException)
        {
            // Leave it for the OS temp cleanup.
        }
    }

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(source))
        {
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        }

        foreach (var directory in Directory.GetDirectories(source))
        {
            var name = Path.GetFileName(directory);
            if (name is "bin" or "obj")
            {
                continue;
            }

            CopyDirectory(directory, Path.Combine(target, name));
        }
    }
}
