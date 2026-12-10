using MigrationTrimmer.Infrastructure;

namespace MigrationTrimmer.IntegrationTests;

/// <summary>
/// The temporary worktree holds committed files only. Files the build needs that git does not
/// track are explained when the build fails and copied with --include; initialized submodules
/// are copied without asking.
/// </summary>
public sealed class WorktreeInputsTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_ignored_source_file_is_explained_and_copied_with_include()
    {
        var provider = Provider.SqlServer;
        await using var repository = await FixtureRepository.CreateAsync(Token);
        var project = repository.PathOf(provider.MigrationsProject);
        await File.AppendAllTextAsync(repository.PathOf(".gitignore"), "Local/\n", Token);
        Directory.CreateDirectory(Path.Combine(project, "Local"));
        await File.WriteAllTextAsync(Path.Combine(project, "Local", "LocalSettings.cs"),
            "namespace Shop;\n\ninternal static class LocalSettings\n{\n    public const int Value = 1;\n}\n", Token);
        await File.WriteAllTextAsync(Path.Combine(project, "UsesLocalSettings.cs"),
            "namespace Shop;\n\ninternal static class UsesLocalSettings\n{\n    public static int Value => LocalSettings.Value;\n}\n", Token);
        await repository.CommitAllAsync("Code that needs an ignored file", Token);

        var failed = await repository.TrimAsync(provider, Token, "--dry-run");

        Assert.True(failed.ExitCode == ExitCodes.BuildError, failed.ToString());
        Assert.Contains("Build failed in the temporary worktree", failed.Error, StringComparison.Ordinal);
        Assert.Contains("Ignored by git, so not in the worktree", failed.Error, StringComparison.Ordinal);
        Assert.Contains(Path.Combine(project, "Local"), failed.Error, StringComparison.Ordinal);

        var trim = await repository.TrimAsync(provider, Token, "--dry-run", "--include", Path.Combine(project, "Local"));

        Assert.True(trim.ExitCode == ExitCodes.Success, trim.ToString());
    }

    [Fact]
    public async Task An_ignored_referenced_project_is_named_with_the_include_to_add()
    {
        var provider = Provider.SqlServer;
        await using var repository = await FixtureRepository.CreateAsync(Token);
        var extras = repository.PathOf("Shop.Extras");
        Directory.CreateDirectory(extras);
        await File.WriteAllTextAsync(Path.Combine(extras, "Shop.Extras.csproj"),
            "<Project Sdk=\"Microsoft.NET.Sdk\" />\n", Token);
        await File.WriteAllTextAsync(Path.Combine(extras, "Extra.cs"),
            "namespace Shop.Extras;\n\npublic static class Extra\n{\n    public const int Value = 1;\n}\n", Token);
        await File.AppendAllTextAsync(repository.PathOf(".gitignore"), "Shop.Extras/\n", Token);

        var projectFile = repository.PathOf(Path.Combine(provider.MigrationsProject, "Shop.SqlServer.csproj"));
        var csproj = await File.ReadAllTextAsync(projectFile, Token);
        await File.WriteAllTextAsync(projectFile, csproj.Replace(
            "</Project>",
            "  <ItemGroup>\n    <ProjectReference Include=\"..\\Shop.Extras\\Shop.Extras.csproj\" />\n  </ItemGroup>\n</Project>",
            StringComparison.Ordinal), Token);
        await File.WriteAllTextAsync(repository.PathOf(Path.Combine(provider.MigrationsProject, "UsesExtra.cs")),
            "namespace Shop;\n\ninternal static class UsesExtra\n{\n    public static int Value => Shop.Extras.Extra.Value;\n}\n", Token);
        await repository.CommitAllAsync("Reference to an ignored project", Token);

        var failed = await repository.TrimAsync(provider, Token, "--dry-run");

        Assert.True(failed.ExitCode == ExitCodes.BuildError, failed.ToString());
        Assert.Contains(
            $"Shop.Extras/Shop.Extras.csproj (referenced by Shop.SqlServer.csproj) is ignored by git; add --include {extras}",
            failed.Error,
            StringComparison.Ordinal);
        Assert.Contains("warning MSB9008", failed.Error, StringComparison.Ordinal);
        Assert.DoesNotContain("Ignored by git", failed.Error, StringComparison.Ordinal); // the folder is named above

        var trim = await repository.TrimAsync(provider, Token, "--dry-run", "--include", extras);

        Assert.True(trim.ExitCode == ExitCodes.Success, trim.ToString());
    }

    [Fact]
    public async Task Types_of_transitively_referenced_projects_build_in_the_worktree()
    {
        // Shop.SqlServer -> Shop.Extras -> Shop.Core; Shop.SqlServer uses a Shop.Core type, which
        // reaches its compilation only through the restore graph. On macOS the temp folder is
        // behind a symbolic link (/var -> /private/var, /tmp -> /private/tmp); a worktree under
        // the link path once lost these references in restore.
        var provider = Provider.SqlServer;
        await using var repository = await FixtureRepository.CreateAsync(Token);
        var core = repository.PathOf("Shop.Core");
        var extras = repository.PathOf("Shop.Extras");
        Directory.CreateDirectory(core);
        Directory.CreateDirectory(extras);
        await File.WriteAllTextAsync(Path.Combine(core, "Shop.Core.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />\n", Token);
        await File.WriteAllTextAsync(Path.Combine(core, "CoreValue.cs"),
            "namespace Shop.Core;\n\npublic static class CoreValue\n{\n    public const int Value = 1;\n}\n", Token);
        await File.WriteAllTextAsync(Path.Combine(extras, "Shop.Extras.csproj"),
            "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n    <ProjectReference Include=\"..\\Shop.Core\\Shop.Core.csproj\" />\n  </ItemGroup>\n</Project>\n",
            Token);
        await File.WriteAllTextAsync(Path.Combine(extras, "Extra.cs"),
            "namespace Shop.Extras;\n\npublic static class Extra\n{\n    public const int Value = Shop.Core.CoreValue.Value;\n}\n", Token);

        var projectFile = repository.PathOf(Path.Combine(provider.MigrationsProject, "Shop.SqlServer.csproj"));
        var csproj = await File.ReadAllTextAsync(projectFile, Token);
        await File.WriteAllTextAsync(projectFile, csproj.Replace(
            "</Project>",
            "  <ItemGroup>\n    <ProjectReference Include=\"..\\Shop.Extras\\Shop.Extras.csproj\" />\n  </ItemGroup>\n</Project>",
            StringComparison.Ordinal), Token);
        await File.WriteAllTextAsync(repository.PathOf(Path.Combine(provider.MigrationsProject, "UsesCore.cs")),
            "namespace Shop;\n\ninternal static class UsesCore\n{\n    public static int Value => Shop.Core.CoreValue.Value;\n}\n", Token);
        await repository.CommitAllAsync("Transitive project reference", Token);

        var trim = await repository.TrimAsync(provider, Token, "--dry-run");

        Assert.True(trim.ExitCode == ExitCodes.Success, trim.ToString());
    }

    [Fact]
    public async Task Files_of_an_initialized_submodule_are_in_the_worktree()
    {
        var provider = Provider.SqlServer;
        await using var repository = await FixtureRepository.CreateAsync(Token);

        // A second repository with one source file, added as a submodule inside the project.
        var library = await CreateLibraryRepositoryAsync();
        try
        {
            await repository.GitAsync(Token, "-c", "protocol.file.allow=always", "submodule", "add", "--quiet",
                library, $"{provider.MigrationsProject}/External");
            await File.WriteAllTextAsync(repository.PathOf(Path.Combine(provider.MigrationsProject, "UsesShared.cs")),
                "namespace Shop;\n\ninternal static class UsesShared\n{\n    public static int Value => SharedValue.Value;\n}\n", Token);
            await repository.CommitAllAsync("Code from a submodule", Token);

            var trim = await repository.TrimAsync(provider, Token, "--dry-run");

            Assert.True(trim.ExitCode == ExitCodes.Success, trim.ToString());
        }
        finally
        {
            DeleteQuietly(library);
        }
    }

    [Fact]
    public async Task An_included_folder_brings_only_files_git_does_not_track()
    {
        await using var repository = await FixtureRepository.CreateAsync(Token);
        var folder = repository.PathOf("Config");
        Directory.CreateDirectory(Path.Combine(folder, "bin"));
        await File.WriteAllTextAsync(Path.Combine(folder, "tracked.json"), "committed", Token);
        await repository.CommitAllAsync("Tracked config", Token);
        await File.WriteAllTextAsync(Path.Combine(folder, "tracked.json"), "edited, not committed", Token);
        await File.WriteAllTextAsync(Path.Combine(folder, "local.json"), "untracked", Token);
        await File.WriteAllTextAsync(Path.Combine(folder, ".hidden.json"), "untracked", Token);
        await File.WriteAllTextAsync(Path.Combine(folder, ".git"), "gitdir: ../.git/modules/Config", Token);
        await File.WriteAllTextAsync(Path.Combine(folder, "bin", "out.dll"), "build output", Token);
        var git = await GitRepository.DiscoverAsync(repository.Root, Token);
        var target = Directory.CreateTempSubdirectory("ef-trim-copy-").FullName;
        try
        {
            await Commands.WorktreeInputs.CopyAsync(git, target, await git.GetHeadCommitAsync(Token), [folder], Token);

            var copied = Directory.GetFiles(target, "*", SearchOption.AllDirectories)
                .Select(f => Path.GetRelativePath(target, f).Replace('\\', '/'))
                .Order(StringComparer.Ordinal);
            Assert.Equal(["Config/.hidden.json", "Config/local.json"], copied);
        }
        finally
        {
            Directory.Delete(target, recursive: true);
        }
    }

    [Fact]
    public async Task A_submodule_with_uncommitted_changes_is_refused()
    {
        var provider = Provider.SqlServer;
        await using var repository = await FixtureRepository.CreateAsync(Token);
        var library = await CreateLibraryRepositoryAsync();
        try
        {
            await repository.GitAsync(Token, "-c", "protocol.file.allow=always", "submodule", "add", "--quiet",
                library, $"{provider.MigrationsProject}/External");
            await repository.CommitAllAsync("Submodule", Token);
            await File.AppendAllTextAsync(
                repository.PathOf(Path.Combine(provider.MigrationsProject, "External", "Shared.cs")), "// edited\n", Token);
            var git = await GitRepository.DiscoverAsync(repository.Root, Token);
            var head = await git.GetHeadCommitAsync(Token);
            var target = Directory.CreateTempSubdirectory("ef-trim-copy-").FullName;
            try
            {
                var error = await Assert.ThrowsAsync<TrimmerException>(() =>
                    Commands.WorktreeInputs.CopyAsync(git, target, head, [], Token));

                Assert.Equal(ExitCodes.UsageOrPrecondition, error.ExitCode);
                Assert.Contains($"Submodule '{provider.MigrationsProject}/External'", error.Message, StringComparison.Ordinal);
            }
            finally
            {
                Directory.Delete(target, recursive: true);
            }
        }
        finally
        {
            DeleteQuietly(library);
        }
    }

    /// <summary>A second repository with one source file, to add as a submodule.</summary>
    private static async Task<string> CreateLibraryRepositoryAsync()
    {
        var library = Path.Combine(Path.GetTempPath(), "ef-trim-sub-" + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(library);
        await File.WriteAllTextAsync(Path.Combine(library, "Shared.cs"),
            "namespace Shop;\n\ninternal static class SharedValue\n{\n    public const int Value = 1;\n}\n", Token);
        await GitAsync(library, "init", "--quiet", "--initial-branch=main");
        await GitAsync(library, "add", "-A");
        await GitAsync(library, "-c", "user.name=Fixture", "-c", "user.email=fixture@example.invalid",
            "-c", "commit.gpgsign=false", "commit", "--quiet", "-m", "Shared");
        return library;
    }

    private static void DeleteQuietly(string directory)
    {
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Read-only git objects on Windows: leave it for the OS temp cleanup.
        }
    }

    private static async Task GitAsync(string directory, params string[] args)
    {
        var result = await ProcessRunner.RunAsync("git", args, directory, Token);
        Assert.True(result.Succeeded, $"git {string.Join(' ', args)} failed: {result.CombinedOutput}");
    }
}
