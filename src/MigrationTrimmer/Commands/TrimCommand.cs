using MigrationTrimmer.Designers;
using MigrationTrimmer.Infrastructure;
using MigrationTrimmer.Manifest;
using MigrationTrimmer.Reporting;
using MigrationTrimmer.Sql;

namespace MigrationTrimmer.Commands;

internal sealed record TrimOptions(ProjectOptions Project, int KeepLast, IReadOnlyList<string> Exclude, bool DryRun, bool Partial = true);

/// <summary>
/// A trimmed file; <paramref name="KeptEntities"/> lists the entities a partial trim kept (null for
/// a whole-file trim) and <paramref name="KeyOnlyEntities"/> those it kept with their key only.
/// </summary>
internal sealed record TrimmedFile(
    string MigrationId,
    string Path,
    int LinesRemoved,
    long BytesRemoved,
    IReadOnlyList<string>? KeptEntities = null,
    IReadOnlyList<string>? KeyOnlyEntities = null);

/// <summary>Why files stay in full, as groups the report counts and explains.</summary>
internal enum KeptGroup
{
    SqlDiffers,
    BuildError,
    Newest,
    Excluded,
    SeveralMigrations,
    EnvironmentDependent,
    BaselineThrows,
    NoDesigner,
    NothingRemovable,
    NotOnMainBranch,
    CannotRewrite,
}

internal sealed record KeptFile(string MigrationId, string Reason, KeptGroup Group);

/// <summary>
/// The result of `trim`. <paramref name="MigrationCount"/> counts every migration of the context;
/// those neither trimmed nor kept were skipped (already trimmed, or nothing to remove).
/// </summary>
internal sealed record TrimReport(
    IReadOnlyList<TrimmedFile> Trimmed,
    IReadOnlyList<KeptFile> Kept,
    IReadOnlyList<string> Warnings,
    string? ManifestPath,
    bool DryRun,
    int MigrationCount,
    string MainBranch);

/// <summary>
/// `trim`: removes entity statements from old Designer files and keeps only the files whose
/// removal changes generated SQL (docs/specification.md, section 7).
/// </summary>
internal static class TrimCommand
{
    /// <summary>
    /// Tests only: changes each deep proposal before it is checked, to drive the fallback to
    /// whole entities (no fixture makes a deep proposal change the SQL on its own).
    /// </summary>
    internal static Func<DeepTrimResult, DeepTrimResult>? DeepResultForTests { get; set; }

    public const int MinimumKeepLast = 2;

    public static async Task<TrimReport> RunAsync(TrimOptions options, Reporter reporter, CancellationToken cancellationToken)
    {
        if (options.KeepLast < MinimumKeepLast)
        {
            throw TrimmerException.Precondition($"--keep-last must be at least {MinimumKeepLast}.");
        }

        var migrationsProject = DotnetBuild.ResolveProjectFile(options.Project.Project);
        var startupProject = DotnetBuild.ResolveProjectFile(options.Project.StartupProject ?? options.Project.Project);
        var repository = await GitRepository.DiscoverAsync(Path.GetDirectoryName(migrationsProject)!, cancellationToken)
            .ConfigureAwait(false);

        var changes = await repository.GetTrackedChangesAsync(cancellationToken).ConfigureAwait(false);
        if (changes.Count > 0)
        {
            throw TrimmerException.Precondition(
                "The working tree has uncommitted changes. Commit or stash them first:\n  " +
                string.Join("\n  ", changes.Take(10)));
        }

        var mainBranch = await repository.ResolveMainBranchAsync(options.Project.MainBranch, cancellationToken)
            .ConfigureAwait(false);
        reporter.Line($"Full versions must be on {mainBranch}.");
        var head = await repository.GetHeadCommitAsync(cancellationToken).ConfigureAwait(false);

        // A step still running when an exception leaves is shown as failed (Reporter.Dispose).
        var step = reporter.Start("Building in a temporary worktree");
        await using var workspace = await Workspace.CreateAsync(
                repository, head, options.Project, migrationsProject, startupProject, cancellationToken)
            .ConfigureAwait(false);
        await workspace.BuildOrThrowAsync(restore: true, cancellationToken).ConfigureAwait(false);
        step.Complete();

        step = reporter.Start("Generating baseline SQL, twice to check it is deterministic");
        // Parsing the sources does not depend on the SQL: run it while the harness runs.
        var scanning = Task.Run(() => MigrationSourceScanner.Scan(workspace.MigrationsProjectDirectory), cancellationToken);
        var baseline = await workspace.GenerateSqlAsync(cancellationToken, step.Runs(0, 2)).ConfigureAwait(false);
        var second = await workspace.GenerateSqlAsync(cancellationToken, step.Runs(1, 2)).ConfigureAwait(false);
        var scan = await scanning.ConfigureAwait(false);
        var designers = scan.DesignersOf(baseline.ContextType, baseline.Ids);
        var dependent = scan.EnvironmentDependentIds(designers);

        // A script that differs between two runs proves nothing. It is accepted only from a
        // migration whose Up/Down reads the environment: that file and the previous one are
        // kept in full (PlanAsync), and its up script uses only its own model and its down
        // script only the previous one (dotnet/efcore release/11.0,
        // src/EFCore.Relational/Migrations/Internal/Migrator.cs, GenerateUpSql and
        // GenerateDownSql), so trimming cannot change it. Differences in such migrations are
        // left out of the comparisons (RestorePlanner.WithoutEnvironmentNoise); any other
        // unstable script stops the run.
        var unstable = baseline.Compare(second);
        var unexplained = unstable.Where(d => !dependent.ContainsKey(d.MigrationId)).ToList();
        if (unexplained.Count > 0)
        {
            throw TrimmerException.Precondition(
                "Generated SQL is not deterministic, so it cannot prove anything. Differences between two runs:\n  " +
                string.Join("\n  ", unexplained.Take(10).Select(d => $"{d.MigrationId} {d.Direction.ToString().ToLowerInvariant()}")));
        }

        step.Complete($"{baseline.Migrations.Count} migrations for {baseline.ContextType}");

        step = reporter.Start("Choosing candidates and finding their full versions in git history");
        var plan = await PlanAsync(options, repository, workspace, baseline, designers, dependent, mainBranch, cancellationToken).ConfigureAwait(false);
        step.Complete($"{plan.Candidates.Count} candidates, {plan.Kept.Count} kept in full");
        var kept = plan.Kept;
        var warnings = plan.Warnings;
        foreach (var difference in unstable)
        {
            warnings.Add($"{difference.MigrationId} {difference.Direction.ToString().ToLowerInvariant()}() generates different SQL on each run " +
                         $"({dependent[difference.MigrationId]}); it is left out of the SQL comparison.");
        }

        var trimmed = new Dictionary<string, Candidate>(StringComparer.Ordinal);

        // Pass 1: whole files, rewritten during planning.
        foreach (var candidate in plan.Candidates)
        {
            candidate.Trimmed.Write(candidate.Designer.Path);
            trimmed[candidate.Designer.MigrationId] = candidate;
        }

        var restored = new Dictionary<string, (Candidate File, RestoreReason Reason)>(StringComparer.Ordinal);
        if (trimmed.Count > 0)
        {
            step = reporter.Start($"Trimming {trimmed.Count} candidate files and comparing SQL");
            await CheckSqlAsync(workspace, baseline, dependent, trimmed, (file, reason) => restored[file.Designer.MigrationId] = (file, reason), step, cancellationToken)
                .ConfigureAwait(false);
            step.Complete(restored.Count == 0 ? $"{trimmed.Count} trimmed" : $"{trimmed.Count} trimmed, {restored.Count} back in full");
        }

        // Pass 2: the files pass 1 had to restore keep only what their SQL can need (plans/0003),
        // or, where that version changes SQL, only the entities it can need (ADR-0003).
        var partial = new Dictionary<string, Candidate>(StringComparer.Ordinal);
        // Why the partial version of a file was given up, as the end of its "kept" reason.
        var partialOutcome = new Dictionary<string, string>(StringComparer.Ordinal);
        void RecordPartialOutcome(Candidate file, RestoreReason reason) =>
            partialOutcome[file.Designer.MigrationId] = reason.BuildError ? "its partial trim did not compile" : "a partial trim changed SQL too";
        if (options.Partial)
        {
            foreach (var (id, tables) in baseline.Tables.Where(t => t.Value.UsesError is not null).OrderBy(t => t.Key, StringComparer.Ordinal))
            {
                warnings.Add($"Could not list how the operations of {id} use their tables ({tables.UsesError}); " +
                             "the files whose SQL depends on them keep whole entities.");
            }

            // Each proposal parses and rewrites one file on its own: compute them in parallel,
            // then write them and collect their warnings in migration order.
            var eligible = restored
                .OrderBy(r => r.Key, StringComparer.Ordinal)
                .Where(r => !r.Value.Reason.BuildError)
                .Select(r => (Id: r.Key, r.Value.File, Tables: TablesNeededBy(baseline, r.Key)))
                .Where(r => r.Tables is not null)
                .ToList();
            var proposals = Concurrent.Map(eligible, item =>
            {
                var (id, file, tables) = item;
                var notes = new List<string>();
                var plain = Propose(id, () => PartialTrimmer.Trim(file.Original.Text, tables!), notes) is { } plainResult
                    ? new Candidate(file.Designer, file.Original, file.Original.WithText(plainResult.Text), plainResult.KeptEntities, null)
                    : null;
                var deep = NeedsOf(baseline, id) is { } needs && Propose(id, () => DeepTrimmer.Trim(file.Original.Text, needs), notes) is { } proposed
                                                           && (DeepResultForTests?.Invoke(proposed) ?? proposed) is var deepResult
                                                           && deepResult.Text != plain?.Trimmed.Text
                    ? new Candidate(file.Designer, file.Original, file.Original.WithText(deepResult.Text), deepResult.KeptEntities, deepResult.KeyOnlyEntities)
                    : null;
                return (Id: id, File: file, Plain: plain, Deep: deep, Warnings: notes);
            });

            var fallbacks = new Dictionary<string, Candidate>(StringComparer.Ordinal);
            foreach (var (id, file, plain, deep, notes) in proposals)
            {
                warnings.AddRange(notes);
                if ((deep ?? plain) is not { } first)
                {
                    continue;
                }

                first.Trimmed.Write(file.Designer.Path);
                partial[id] = first;
                if (deep is not null && plain is not null)
                {
                    fallbacks[id] = plain;
                }
            }

            if (partial.Count > 0)
            {
                step = reporter.Start($"Trimming {partial.Count} of them partially and comparing SQL");
                var tried = partial.Count;
                var retry = new Dictionary<string, Candidate>(StringComparer.Ordinal);
                if (!await TryCheckSqlAsync(
                        partial,
                        step,
                        (file, reason) =>
                        {
                            RecordPartialOutcome(file, reason);
                            if (fallbacks.TryGetValue(file.Designer.MigrationId, out var fallback))
                            {
                                retry[file.Designer.MigrationId] = fallback;
                            }
                        }).ConfigureAwait(false))
                {
                    retry.Clear();
                }

                step.Complete(partial.Count == tried
                    ? $"{partial.Count} trimmed partially"
                    : $"{partial.Count} trimmed partially, {tried - partial.Count} back in full");
                if (retry.Count > 0)
                {
                    foreach (var file in retry.Values)
                    {
                        file.Trimmed.Write(file.Designer.Path);
                    }

                    step = reporter.Start($"Trimming {retry.Count} of them less deeply and comparing SQL");
                    if (await TryCheckSqlAsync(retry, step, RecordPartialOutcome).ConfigureAwait(false))
                    {
                        foreach (var (id, file) in retry)
                        {
                            partial[id] = file;
                        }
                    }

                    step.Complete($"{retry.Count} trimmed partially");
                }
            }
        }

        // A trimmer that fails on an unexpected file shape gives no candidate: pass 2 only adds
        // to what pass 1 already verified.
        static T? Propose<T>(string id, Func<T?> trim, List<string> notes)
            where T : class
        {
            try
            {
                return trim();
            }
#pragma warning disable CA1031 // Any failure of a proposal means "no proposal"; the run goes on.
            catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
            {
                notes.Add($"Partial trimming of {id} failed ({ex.GetType().Name}: {ex.Message}); the file stays in full.");
                return null;
            }
        }

        // Pass 2 only adds to a result pass 1 already verified: when it fails, give up its files.
        async Task<bool> TryCheckSqlAsync(Dictionary<string, Candidate> files, Step check, Action<Candidate, RestoreReason> onRestore)
        {
            var all = files.Values.ToList();
            try
            {
                await CheckSqlAsync(workspace, baseline, dependent, files, onRestore, check, cancellationToken).ConfigureAwait(false);
                return true;
            }
            catch (TrimmerException ex)
            {
                foreach (var file in all)
                {
                    file.Original.Write(file.Designer.Path);
                    partial.Remove(file.Designer.MigrationId);
                    partialOutcome.TryAdd(file.Designer.MigrationId, "partial trimming was skipped");
                }

                files.Clear();
                warnings.Add("Partial trimming was skipped for some files: " + ex.Message);
                return false;
            }
        }

        foreach (var (id, (_, reason)) in restored)
        {
            if (!partial.ContainsKey(id))
            {
                kept.Add(new KeptFile(
                    id,
                    partialOutcome.TryGetValue(id, out var outcome) ? $"{reason.Text}; {outcome}" : reason.Text,
                    reason.BuildError ? KeptGroup.BuildError : KeptGroup.SqlDiffers));
            }
        }

        foreach (var (id, file) in partial)
        {
            trimmed[id] = file;
        }

        var trimmedFiles = trimmed.Values
            .OrderBy(t => t.Designer.MigrationId, StringComparer.Ordinal)
            .Select(t => new TrimmedFile(
                t.Designer.MigrationId,
                ToRealPath(repository, workspace, t.Designer.Path),
                CountLines(t.Original.Text) - CountLines(t.Trimmed.Text),
                t.Original.ToBytes().LongLength - t.Trimmed.ToBytes().LongLength,
                t.KeptEntities,
                t.KeyOnlyEntities is { Count: > 0 } ? t.KeyOnlyEntities : null))
            .ToList();

        string? manifestPath = null;
        if (!options.DryRun && trimmed.Count > 0)
        {
            step = reporter.Start($"Writing {trimmed.Count} trimmed files and the manifest");
            manifestPath = await ApplyAsync(repository, workspace, head, plan.ManifestDirectory, trimmed.Values.ToList(), cancellationToken)
                .ConfigureAwait(false);
            step.Complete();
        }

        return new TrimReport(
            trimmedFiles,
            kept.OrderBy(k => k.MigrationId, StringComparer.Ordinal).ToList(),
            warnings,
            manifestPath,
            options.DryRun,
            baseline.Ids.Count,
            mainBranch);
    }

    private sealed record Candidate(
        DesignerFileInfo Designer,
        SourceFile Original,
        SourceFile Trimmed,
        IReadOnlyList<string>? KeptEntities,
        IReadOnlyList<string>? KeyOnlyEntities);

    /// <summary>Why a check restored a file's full version.</summary>
    private sealed record RestoreReason(string Text, bool BuildError);

    /// <summary>
    /// Builds and compares SQL with the baseline until nothing differs, restoring the full
    /// version of every file that explains a difference (up(N): file N; down(N): file N-1) or
    /// does not compile. Each script depends on the model of exactly one file (dotnet/efcore
    /// release/11.0, src/EFCore.Relational/Migrations/Internal/Migrator.cs, Migrator.GenerateUpSql
    /// and GenerateDownSql), so a restore never creates a new difference elsewhere.
    /// </summary>
    private static async Task CheckSqlAsync(
        Workspace workspace,
        SqlSnapshot baseline,
        IReadOnlyDictionary<string, string> environmentDependent,
        Dictionary<string, Candidate> trimmed,
        Action<Candidate, RestoreReason> onRestore,
        Step step,
        CancellationToken cancellationToken)
    {
        var iteration = 0;
        while (trimmed.Count > 0)
        {
            iteration++;
            step.SetStatus($"pass {iteration}: building");
            var build = await workspace.BuildAsync(restore: false, cancellationToken).ConfigureAwait(false);
            if (!build.Succeeded)
            {
                var broken = trimmed.Values
                    .Where(t => build.Errors.Any(e => Paths.Same(e.File, t.Designer.Path)))
                    .ToList();
                if (broken.Count == 0)
                {
                    throw TrimmerException.Build(
                        "The build failed outside the trimmed files:\n" + Workspace.DescribeBuildFailure(build));
                }

                foreach (var file in broken)
                {
                    var error = build.Errors.First(e => Paths.Same(e.File, file.Designer.Path));
                    Restore(file.Designer.MigrationId, new RestoreReason($"build error {error.Code}", BuildError: true));
                }

                step.Detail($"pass {iteration}: {broken.Count} trimmed file(s) did not compile; back in full");
                continue;
            }

            step.SetStatus($"pass {iteration}: generating SQL");
            var snapshot = await workspace.GenerateSqlAsync(cancellationToken, step.Runs(0, 1)).ConfigureAwait(false);
            var trimmedIds = trimmed.Keys.ToHashSet(StringComparer.Ordinal);
            var differences = RestorePlanner.WithoutEnvironmentNoise(baseline.Compare(snapshot), baseline.Ids, environmentDependent, trimmedIds);
            if (differences.Count == 0)
            {
                step.Detail($"pass {iteration}: no SQL differences");
                return;
            }

            var toRestore = RestorePlanner.FilesToRestore(differences, baseline.Ids, trimmedIds);
            step.Detail($"pass {iteration}: {differences.Count} SQL difference(s); {toRestore.Count} file(s) back in full");
            if (toRestore.Count == 0)
            {
                throw new TrimmerException(
                    ExitCodes.SqlDiffers,
                    "SQL differs, but no trimmed file explains it:\n  " +
                    string.Join("\n  ", differences.Take(10).Select(d => $"{d.MigrationId} {d.Direction}: {d.Reason}")));
            }

            foreach (var (id, reason) in toRestore)
            {
                Restore(id, new RestoreReason(reason, BuildError: false));
            }
        }

        void Restore(string id, RestoreReason reason)
        {
            var file = trimmed[id];
            file.Original.Write(file.Designer.Path);
            trimmed.Remove(id);
            onRestore(file, reason);
        }
    }

    /// <summary>
    /// Tables whose model file <paramref name="id"/> provides: those of Up(id), generated with
    /// this model, and those of Down(next), generated with it as the previous model (dotnet/efcore
    /// release/11.0, src/EFCore.Relational/Migrations/Internal/Migrator.cs, GenerateUpSql and
    /// GenerateDownSql). Null when the harness could not list them.
    /// </summary>
    internal static IReadOnlyCollection<string>? TablesNeededBy(SqlSnapshot baseline, string id)
    {
        var ids = baseline.Ids;
        var index = IndexOf(ids, id);
        if (index < 0 || !baseline.Tables.TryGetValue(id, out var own) || own.Up is null)
        {
            return null;
        }

        var tables = new HashSet<string>(own.Up, StringComparer.Ordinal);
        if (index + 1 < ids.Count)
        {
            if (!baseline.Tables.TryGetValue(ids[index + 1], out var next) || next.Down is null)
            {
                return null;
            }

            tables.UnionWith(next.Down);
        }

        return tables;
    }

    /// <summary>
    /// What the SQL generated with model <paramref name="id"/> can need, from the operations of
    /// Up(id) and Down(next) (see <see cref="TablesNeededBy"/>). Null when the harness could not
    /// list them.
    /// </summary>
    internal static ModelNeeds? NeedsOf(SqlSnapshot baseline, string id)
    {
        var ids = baseline.Ids;
        var index = IndexOf(ids, id);
        if (index < 0 || !baseline.Tables.TryGetValue(id, out var own) || own.UpUses is null)
        {
            return null;
        }

        var uses = new List<TableUse>(own.UpUses);
        if (index + 1 < ids.Count)
        {
            if (!baseline.Tables.TryGetValue(ids[index + 1], out var next) || next.DownUses is null)
            {
                return null;
            }

            uses.AddRange(next.DownUses);
        }

        return new ModelNeeds(uses);
    }

    private sealed record Plan(
        IReadOnlyList<Candidate> Candidates,
        List<KeptFile> Kept,
        List<string> Warnings,
        string ManifestDirectory);

    private static async Task<Plan> PlanAsync(
        TrimOptions options,
        GitRepository repository,
        Workspace workspace,
        SqlSnapshot baseline,
        List<DesignerFileInfo> designers,
        IReadOnlyDictionary<string, string> environmentDependent,
        string mainBranch,
        CancellationToken cancellationToken)
    {
        var ids = baseline.Ids;

        var duplicate = designers.GroupBy(d => d.MigrationId, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
        {
            throw TrimmerException.Precondition(
                $"Migration '{duplicate.Key}' has BuildTargetModel in more than one file: " +
                string.Join(", ", duplicate.Select(d => Path.GetFileName(d.Path))));
        }

        if (designers.Count == 0)
        {
            throw TrimmerException.Precondition($"No Designer files for {baseline.ContextType} found in the migrations project.");
        }

        var byId = designers.ToDictionary(d => d.MigrationId, StringComparer.Ordinal);
        var manifestDirectory = ToRealPath(repository, workspace, CommonDirectory(designers.Select(d => d.Path)));
        // Files listed in any manifest under the project are already trimmed, also when this
        // run's manifest directory differs from the one that recorded them.
        // They are skipped and reported in neither list, whatever other rule applies to them.
        var listedPaths = TrimManifest.ListedPaths(ToRealPath(repository, workspace, workspace.MigrationsProjectDirectory));
        var alreadyTrimmed = designers
            .Where(d => listedPaths.Contains(Path.GetFullPath(ToRealPath(repository, workspace, d.Path))))
            .Select(d => d.MigrationId)
            .ToHashSet(StringComparer.Ordinal);

        var reasons = new Dictionary<string, (string Text, KeptGroup Group)>(StringComparer.Ordinal);
        void Keep(string? id, KeptGroup group, string reason)
        {
            if (id is not null && !alreadyTrimmed.Contains(id))
            {
                reasons.TryAdd(id, (reason, group));
            }
        }

        string? Previous(string id)
        {
            var index = IndexOf(ids, id);
            return index > 0 ? ids[index - 1] : null;
        }

        foreach (var id in ids.Skip(Math.Max(0, ids.Count - options.KeepLast)))
        {
            Keep(id, KeptGroup.Newest, $"newest {options.KeepLast} (--keep-last)");
        }

        var warnings = new List<string>();
        foreach (var exclude in options.Exclude)
        {
            var matches = ids.Where(id => MatchesMigration(id, exclude)).ToList();
            if (matches.Count == 0)
            {
                warnings.Add($"--exclude '{exclude}' matches no migration.");
            }

            foreach (var match in matches)
            {
                Keep(match, KeptGroup.Excluded, "excluded (--exclude)");
            }
        }

        // The rewriter works on whole files: a file with BuildTargetModel for several migrations
        // could not be restored for one of them alone, so such files are never trimmed.
        foreach (var group in designers.GroupBy(d => d.Path, StringComparer.Ordinal).Where(g => g.Count() > 1))
        {
            foreach (var designer in group)
            {
                Keep(designer.MigrationId, KeptGroup.SeveralMigrations, $"{Path.GetFileName(group.Key)} holds more than one migration");
            }
        }

        foreach (var (id, reason) in environmentDependent)
        {
            warnings.Add($"{id}: {reason}; a SQL diff on one machine cannot prove it. Its model and the previous one are kept.");
            Keep(id, KeptGroup.EnvironmentDependent, $"environment-dependent: {reason}");
            Keep(Previous(id), KeptGroup.EnvironmentDependent, $"environment-dependent next migration ({id})");
        }

        foreach (var migration in baseline.Migrations)
        {
            // Only the default scripts: providers may not support idempotent scripts at all
            // (SQLite throws for every one); those failures are compared like any other outcome.
            if (migration.Up.Failed)
            {
                Keep(migration.Id, KeptGroup.BaselineThrows, "baseline up() throws");
            }

            if (migration.Down.Failed)
            {
                Keep(Previous(migration.Id), KeptGroup.BaselineThrows, $"baseline down() of {migration.Id} throws");
            }
        }

        var pending = new List<(DesignerFileInfo Designer, string RelativePath)>();
        foreach (var id in ids)
        {
            if (!byId.TryGetValue(id, out var designer))
            {
                Keep(id, KeptGroup.NoDesigner, "no Designer file found");
            }

            if (reasons.ContainsKey(id) || designer is null || alreadyTrimmed.Contains(id))
            {
                continue;
            }

            pending.Add((designer, repository.RelativePath(ToRealPath(repository, workspace, designer.Path))));
        }

        // One rewrite and two git processes per file, independent of each other: run them in
        // parallel. A file with nothing to remove is left alone; one whose entity statements
        // cannot be removed, or whose full version is not on the main branch, is kept.
        var proposals = await Concurrent.MapAsync(pending, async (file, token) =>
            {
                var original = SourceFile.Read(file.Designer.Path);
                TrimResult result;
                try
                {
                    result = DesignerRewriter.Trim(original.Text);
                }
                catch (InvalidOperationException ex)
                {
                    return (Candidate: (Candidate?)null, Keep: ((string Text, KeptGroup Group)?)(ex.Message, KeptGroup.CannotRewrite));
                }

                if (result.RemovedStatements == 0)
                {
                    return (null, result.KeptStatements == 0
                        ? null
                        : ("no entity statement can be removed safely (comments, directives or other code on their lines)", KeptGroup.NothingRemovable));
                }

                var commit = await repository.GetLastCommitTouchingAsync(file.RelativePath, token).ConfigureAwait(false);
                return commit is not null && await repository.IsAncestorAsync(commit, mainBranch, token).ConfigureAwait(false)
                    ? (new Candidate(file.Designer, original, original.WithText(result.Text), null, null), null)
                    : (null, ($"full version is not on {mainBranch} yet", KeptGroup.NotOnMainBranch));
            },
            cancellationToken).ConfigureAwait(false);

        var candidates = new List<Candidate>();
        for (var i = 0; i < pending.Count; i++)
        {
            if (proposals[i].Candidate is { } candidate)
            {
                candidates.Add(candidate);
            }
            else if (proposals[i].Keep is { } reason)
            {
                Keep(pending[i].Designer.MigrationId, reason.Group, reason.Text);
            }
        }

        var kept = reasons.Select(r => new KeptFile(r.Key, r.Value.Text, r.Value.Group)).ToList();
        return new Plan(candidates, kept, warnings, manifestDirectory);
    }

    private static async Task<string> ApplyAsync(
        GitRepository repository,
        Workspace workspace,
        string head,
        string manifestDirectory,
        IReadOnlyList<Candidate> files,
        CancellationToken cancellationToken)
    {
        // The user's tree must still hold exactly what the worktree started from.
        if (!string.Equals(await repository.GetHeadCommitAsync(cancellationToken).ConfigureAwait(false), head, StringComparison.Ordinal)
            || (await repository.GetTrackedChangesAsync(cancellationToken).ConfigureAwait(false)).Count > 0)
        {
            throw TrimmerException.Precondition(
                "The repository changed while the tool was running (new commit, branch switch or edits). Nothing was written.");
        }

        var targets = files.Select(f => (File: f, Real: ToRealPath(repository, workspace, f.Designer.Path))).ToList();
        foreach (var (file, real) in targets)
        {
            if (!File.Exists(real) || !File.ReadAllBytes(real).AsSpan().SequenceEqual(file.Original.ToBytes()))
            {
                throw TrimmerException.Precondition($"'{real}' changed while the tool was running. Nothing was written.");
            }
        }

        var manifest = TrimManifest.Load(Path.Combine(manifestDirectory, TrimManifest.FileName));
        var entries = await Concurrent.MapAsync(targets, async (target, token) =>
            {
                var real = target.Real;
                var relative = repository.RelativePath(real);
                var commit = await repository.GetLastCommitTouchingAsync(relative, token).ConfigureAwait(false)
                             ?? throw TrimmerException.Precondition($"'{relative}' is not committed.");
                var sha = await repository.GetBlobSha256Async(commit, relative, token).ConfigureAwait(false);
                return (Key: manifest.KeyFor(real), Entry: new ManifestEntry(commit, sha));
            },
            cancellationToken).ConfigureAwait(false);
        foreach (var (key, entry) in entries)
        {
            manifest.Set(key, entry);
        }

        // Manifest first: an entry without a trimmed file is harmless (restore rewrites the same
        // content), a trimmed file without an entry could not be restored by the tool.
        manifest.Save();
        foreach (var (file, real) in targets)
        {
            file.Trimmed.Write(real);
        }

        return manifest.Path;
    }

    /// <summary>Matches a full id (20240101120000_AddOrders), its name (AddOrders) or its timestamp.</summary>
    internal static bool MatchesMigration(string id, string value) =>
        string.Equals(id, value, StringComparison.Ordinal)
        || id.EndsWith("_" + value, StringComparison.Ordinal)
        || id.StartsWith(value + "_", StringComparison.Ordinal);

    internal static string CommonDirectory(IEnumerable<string> files)
    {
        string[]? common = null;
        foreach (var file in files)
        {
            var parts = Path.GetDirectoryName(Path.GetFullPath(file))!.Split(Path.DirectorySeparatorChar);
            if (common is null)
            {
                common = parts;
                continue;
            }

            var length = 0;
            while (length < common.Length && length < parts.Length && common[length] == parts[length])
            {
                length++;
            }

            common = common[..length];
        }

        if (common is null || common.Length == 0)
        {
            throw new ArgumentException("No files.", nameof(files));
        }

        var joined = string.Join(Path.DirectorySeparatorChar, common);
        return joined.Length == 0 ? Path.DirectorySeparatorChar.ToString() : joined;
    }

    private static string ToRealPath(GitRepository repository, Workspace workspace, string worktreePath) =>
        Path.Combine(repository.Root, Path.GetRelativePath(workspace.Root, worktreePath));

    private static int IndexOf(IReadOnlyList<string> ids, string id)
    {
        for (var i = 0; i < ids.Count; i++)
        {
            if (string.Equals(ids[i], id, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    private static int CountLines(string text) => text.Count(c => c == '\n');
}
