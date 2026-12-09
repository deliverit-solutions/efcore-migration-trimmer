using MigrationTrimmer.Infrastructure;
using MigrationTrimmer.Sql;

namespace MigrationTrimmer.Commands;

/// <summary>Options shared by the commands that build the user's projects.</summary>
internal sealed record ProjectOptions(
    string Project,
    string? StartupProject,
    string? Context,
    BuildSettings Build,
    IReadOnlyList<string> AppArgs,
    string? MainBranch);

/// <summary>
/// A temporary git worktree of the user's repository. All builds and experiments happen here;
/// the user's working tree is only read. Disposing removes the worktree on every exit path.
/// </summary>
internal sealed class Workspace : IAsyncDisposable
{
    private readonly GitRepository _repository;
    private readonly ProjectOptions _options;
    private ProjectOutputs? _startupOutputs;
    private ProjectOutputs? _migrationsOutputs;

    private Workspace(GitRepository repository, string root, ProjectOptions options, string migrationsProject, string startupProject)
    {
        _repository = repository;
        _options = options;
        Root = root;
        MigrationsProjectFile = Map(migrationsProject);
        StartupProjectFile = Map(startupProject);
    }

    public string Root { get; }

    public string MigrationsProjectFile { get; }

    public string StartupProjectFile { get; }

    public string MigrationsProjectDirectory => Path.GetDirectoryName(MigrationsProjectFile)!;

    public static async Task<Workspace> CreateAsync(
        GitRepository repository,
        string commit,
        ProjectOptions options,
        string migrationsProject,
        string startupProject,
        CancellationToken cancellationToken)
    {
        var root = Path.Combine(Path.GetTempPath(), "ef-trim-" + Guid.NewGuid().ToString("N")[..12]);
        try
        {
            await repository.AddWorktreeAsync(root, commit, cancellationToken).ConfigureAwait(false);
            return new Workspace(repository, root, options, migrationsProject, startupProject);
        }
        catch
        {
            // A failed or cancelled `git worktree add` can leave a registered, partial worktree.
            await repository.RemoveWorktreeAsync(root).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Maps a path in the user's working tree to the same path in this worktree.</summary>
    public string Map(string realPath) =>
        Path.Combine(Root, _repository.RelativePath(realPath).Replace('/', Path.DirectorySeparatorChar));

    public Task<BuildResult> BuildAsync(bool restore, CancellationToken cancellationToken) =>
        DotnetBuild.BuildAsync(StartupProjectFile, _options.Build, restore, cancellationToken);

    /// <summary>Builds (restore on first use) and fails with exit code 3 on errors.</summary>
    public async Task BuildOrThrowAsync(bool restore, CancellationToken cancellationToken)
    {
        var result = await BuildAsync(restore, cancellationToken).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            throw TrimmerException.Build("Build failed:\n" + DescribeBuildFailure(result));
        }
    }

    public async Task<SqlSnapshot> GenerateSqlAsync(CancellationToken cancellationToken)
    {
        _startupOutputs ??= await DotnetBuild.GetOutputsAsync(StartupProjectFile, _options.Build, cancellationToken)
            .ConfigureAwait(false);
        _migrationsOutputs ??= string.Equals(MigrationsProjectFile, StartupProjectFile, StringComparison.Ordinal)
            ? _startupOutputs
            : await DotnetBuild.GetOutputsAsync(MigrationsProjectFile, _options.Build, cancellationToken).ConfigureAwait(false);

        var target = new HarnessTarget(
            _startupOutputs,
            Path.GetDirectoryName(StartupProjectFile)!,
            _migrationsOutputs,
            _options.Context,
            _options.AppArgs);
        return await HarnessRunner.GenerateAsync(target, cancellationToken).ConfigureAwait(false);
    }

    public static string DescribeBuildFailure(BuildResult result) =>
        result.Errors.Count > 0
            ? string.Join('\n', result.Errors.Take(20).Select(e => "  " + e))
            : result.Output.Trim();

    public async ValueTask DisposeAsync() => await _repository.RemoveWorktreeAsync(Root).ConfigureAwait(false);
}
