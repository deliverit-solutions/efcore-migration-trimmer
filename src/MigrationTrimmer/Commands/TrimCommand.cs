using MigrationTrimmer.Designers;
using MigrationTrimmer.Infrastructure;
using MigrationTrimmer.Manifest;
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

internal sealed record KeptFile(string MigrationId, string Reason);

internal sealed record TrimReport(
    IReadOnlyList<TrimmedFile> Trimmed,
    IReadOnlyList<KeptFile> Kept,
    IReadOnlyList<string> Warnings,
    string? ManifestPath,
    bool DryRun);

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

    public static async Task<TrimReport> RunAsync(TrimOptions options, TextWriter log, CancellationToken cancellationToken)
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
        var head = await repository.GetHeadCommitAsync(cancellationToken).ConfigureAwait(false);

        await using var workspace = await Workspace.CreateAsync(
                repository, head, options.Project, migrationsProject, startupProject, cancellationToken)
            .ConfigureAwait(false);

        log.WriteLine("Building in a temporary worktree...");
        await workspace.BuildOrThrowAsync(restore: true, cancellationToken).ConfigureAwait(false);

        log.WriteLine("Generating baseline SQL (twice, to check it is deterministic)...");
        var baseline = await workspace.GenerateSqlAsync(cancellationToken).ConfigureAwait(false);
        var second = await workspace.GenerateSqlAsync(cancellationToken).ConfigureAwait(false);
        var unstable = baseline.Compare(second);
        if (unstable.Count > 0)
        {
            throw TrimmerException.Precondition(
                "Generated SQL is not deterministic, so it cannot prove anything. Differences between two runs:\n  " +
                string.Join("\n  ", unstable.Take(10).Select(d => $"{d.MigrationId} {d.Direction.ToString().ToLowerInvariant()}")));
        }

        log.WriteLine($"{baseline.Migrations.Count} migrations for {baseline.ContextType}.");

        var plan = await PlanAsync(options, repository, workspace, baseline, mainBranch, cancellationToken).ConfigureAwait(false);
        var kept = plan.Kept;
        var warnings = plan.Warnings;
        var trimmed = new Dictionary<string, Candidate>(StringComparer.Ordinal);

        // Pass 1: whole files.
        // Parsing and rewriting are independent per file: run them in parallel, write in order.
        var rewrites = Concurrent.Map(plan.Candidates, designer =>
        {
            var original = SourceFile.Read(designer.Path);
            try
            {
                return (Designer: designer, Original: original, Updated: original.WithText(DesignerRewriter.Trim(original.Text).Text), Error: (string?)null);
            }
            catch (InvalidOperationException ex)
            {
                return (Designer: designer, Original: original, Updated: (SourceFile?)null, Error: ex.Message);
            }
        });
        foreach (var (designer, original, updated, error) in rewrites)
        {
            if (updated is null)
            {
                kept.Add(new KeptFile(designer.MigrationId, error!));
                continue;
            }

            updated.Write(designer.Path);
            trimmed[designer.MigrationId] = new Candidate(designer, original, updated, null, null);
        }

        log.WriteLine($"Trimmed {trimmed.Count} candidate files; checking SQL...");
        var restored = new Dictionary<string, (Candidate File, string Reason)>(StringComparer.Ordinal);
        await CheckSqlAsync(workspace, baseline, trimmed, (file, reason) => restored[file.Designer.MigrationId] = (file, reason), log, cancellationToken)
            .ConfigureAwait(false);

        // Pass 2: the files pass 1 had to restore keep only what their SQL can need (plans/0003),
        // or, where that version changes SQL, only the entities it can need (ADR-0003).
        var partial = new Dictionary<string, Candidate>(StringComparer.Ordinal);
        var partialChecked = new HashSet<string>(StringComparer.Ordinal);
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
                .Where(r => !r.Value.Reason.StartsWith("build error", StringComparison.Ordinal))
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
                partialChecked.Add(id);
                if (deep is not null && plain is not null)
                {
                    fallbacks[id] = plain;
                }
            }

            if (partial.Count > 0)
            {
                log.WriteLine($"Trimmed {partial.Count} kept files partially; checking SQL...");
                var retry = new Dictionary<string, Candidate>(StringComparer.Ordinal);
                if (!await TryCheckSqlAsync(
                        partial,
                        (file, _) =>
                        {
                            if (fallbacks.TryGetValue(file.Designer.MigrationId, out var fallback))
                            {
                                retry[file.Designer.MigrationId] = fallback;
                            }
                        }).ConfigureAwait(false))
                {
                    retry.Clear();
                }

                if (retry.Count > 0)
                {
                    foreach (var file in retry.Values)
                    {
                        file.Trimmed.Write(file.Designer.Path);
                    }

                    log.WriteLine($"Trimmed {retry.Count} of them less deeply; checking SQL...");
                    if (await TryCheckSqlAsync(retry, (_, _) => { }).ConfigureAwait(false))
                    {
                        foreach (var (id, file) in retry)
                        {
                            partial[id] = file;
                        }
                    }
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
        async Task<bool> TryCheckSqlAsync(Dictionary<string, Candidate> files, Action<Candidate, string> onRestore)
        {
            var all = files.Values.ToList();
            try
            {
                await CheckSqlAsync(workspace, baseline, files, onRestore, log, cancellationToken).ConfigureAwait(false);
                return true;
            }
            catch (TrimmerException ex)
            {
                foreach (var file in all)
                {
                    file.Original.Write(file.Designer.Path);
                    partial.Remove(file.Designer.MigrationId);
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
                kept.Add(new KeptFile(id, partialChecked.Contains(id) ? reason + "; a partial trim changed SQL too" : reason));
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
            manifestPath = await ApplyAsync(repository, workspace, head, plan.ManifestDirectory, trimmed.Values.ToList(), cancellationToken)
                .ConfigureAwait(false);
        }

        return new TrimReport(
            trimmedFiles,
            kept.OrderBy(k => k.MigrationId, StringComparer.Ordinal).ToList(),
            warnings,
            manifestPath,
            options.DryRun);
    }

    private sealed record Candidate(
        DesignerFileInfo Designer,
        SourceFile Original,
        SourceFile Trimmed,
        IReadOnlyList<string>? KeptEntities,
        IReadOnlyList<string>? KeyOnlyEntities);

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
        Dictionary<string, Candidate> trimmed,
        Action<Candidate, string> onRestore,
        TextWriter log,
        CancellationToken cancellationToken)
    {
        var iteration = 0;
        while (trimmed.Count > 0)
        {
            iteration++;
            var build = await workspace.BuildAsync(restore: false, cancellationToken).ConfigureAwait(false);
            if (!build.Succeeded)
            {
                var broken = trimmed.Values
                    .Where(t => build.Errors.Any(e => SamePath(e.File, t.Designer.Path)))
                    .ToList();
                if (broken.Count == 0)
                {
                    throw TrimmerException.Build(
                        "The build failed outside the trimmed files:\n" + Workspace.DescribeBuildFailure(build));
                }

                foreach (var file in broken)
                {
                    var error = build.Errors.First(e => SamePath(e.File, file.Designer.Path));
                    Restore(file.Designer.MigrationId, $"build error {error.Code}");
                }

                continue;
            }

            var snapshot = await workspace.GenerateSqlAsync(cancellationToken).ConfigureAwait(false);
            var differences = baseline.Compare(snapshot);
            log.WriteLine($"  pass {iteration}: {differences.Count} SQL difference(s)");
            if (differences.Count == 0)
            {
                return;
            }

            var toRestore = RestorePlanner.FilesToRestore(differences, baseline.Ids, trimmed.Keys.ToHashSet(StringComparer.Ordinal));
            if (toRestore.Count == 0)
            {
                throw new TrimmerException(
                    ExitCodes.SqlDiffers,
                    "SQL differs, but no trimmed file explains it:\n  " +
                    string.Join("\n  ", differences.Take(10).Select(d => $"{d.MigrationId} {d.Direction}: {d.Reason}")));
            }

            foreach (var (id, reason) in toRestore)
            {
                Restore(id, reason);
            }
        }

        void Restore(string id, string reason)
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

    private enum CandidateState
    {
        Candidate,
        NothingToRemove,
        NotOnMainBranch,
    }

    private sealed record Plan(
        IReadOnlyList<DesignerFileInfo> Candidates,
        List<KeptFile> Kept,
        List<string> Warnings,
        string ManifestDirectory);

    private static async Task<Plan> PlanAsync(
        TrimOptions options,
        GitRepository repository,
        Workspace workspace,
        SqlSnapshot baseline,
        string mainBranch,
        CancellationToken cancellationToken)
    {
        var ids = baseline.Ids;
        var (allDesigners, dependencies) = MigrationSourceScanner.Scan(workspace.MigrationsProjectDirectory);
        var designers = allDesigners
            .Where(d => d.ContextName is null || ContextMatches(d.ContextName, baseline.ContextType))
            .Where(d => ids.Contains(d.MigrationId, StringComparer.Ordinal))
            .ToList();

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
        var manifest = TrimManifest.Load(Path.Combine(manifestDirectory, TrimManifest.FileName));

        var reasons = new Dictionary<string, string>(StringComparer.Ordinal);
        void Keep(string? id, string reason)
        {
            if (id is not null)
            {
                reasons.TryAdd(id, reason);
            }
        }

        string? Previous(string id)
        {
            var index = IndexOf(ids, id);
            return index > 0 ? ids[index - 1] : null;
        }

        foreach (var id in ids.Skip(Math.Max(0, ids.Count - options.KeepLast)))
        {
            Keep(id, $"newest {options.KeepLast} (--keep-last)");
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
                Keep(match, "excluded (--exclude)");
            }
        }

        // The rewriter works on whole files: a file with BuildTargetModel for several migrations
        // could not be restored for one of them alone, so such files are never trimmed.
        foreach (var group in designers.GroupBy(d => d.Path, StringComparer.Ordinal).Where(g => g.Count() > 1))
        {
            foreach (var designer in group)
            {
                Keep(designer.MigrationId, $"{Path.GetFileName(group.Key)} holds more than one migration");
            }
        }

        foreach (var dependency in dependencies)
        {
            var id = designers.FirstOrDefault(d => d.ClassFullName == dependency.ClassFullName)?.MigrationId;
            if (id is null)
            {
                continue;
            }

            warnings.Add($"{id}: {dependency.Reason}; a SQL diff on one machine cannot prove it. Its model and the previous one are kept.");
            Keep(id, $"environment-dependent: {dependency.Reason}");
            Keep(Previous(id), $"environment-dependent next migration ({id})");
        }

        foreach (var migration in baseline.Migrations)
        {
            // Only the default scripts: providers may not support idempotent scripts at all
            // (SQLite throws for every one); those failures are compared like any other outcome.
            if (migration.Up.Failed)
            {
                Keep(migration.Id, "baseline up() throws");
            }

            if (migration.Down.Failed)
            {
                Keep(Previous(migration.Id), $"baseline down() of {migration.Id} throws");
            }
        }

        var pending = new List<(DesignerFileInfo Designer, string RelativePath)>();
        foreach (var id in ids)
        {
            if (!byId.TryGetValue(id, out var designer))
            {
                Keep(id, "no Designer file found");
            }

            if (reasons.ContainsKey(id) || designer is null)
            {
                continue;
            }

            var realPath = ToRealPath(repository, workspace, designer.Path);
            if (manifest.Files.ContainsKey(manifest.KeyFor(realPath)))
            {
                continue; // Already trimmed in an earlier run.
            }

            pending.Add((designer, repository.RelativePath(realPath)));
        }

        // One parse and two git processes per file, independent of each other: run them in parallel.
        var states = await Concurrent.MapAsync(pending, async (file, token) =>
            {
                if (DesignerRewriter.CountEntityStatements(SourceFile.Read(file.Designer.Path).Text) == 0)
                {
                    return CandidateState.NothingToRemove;
                }

                var commit = await repository.GetLastCommitTouchingAsync(file.RelativePath, token).ConfigureAwait(false);
                return commit is not null && await repository.IsAncestorAsync(commit, mainBranch, token).ConfigureAwait(false)
                    ? CandidateState.Candidate
                    : CandidateState.NotOnMainBranch;
            },
            cancellationToken).ConfigureAwait(false);

        var candidates = new List<DesignerFileInfo>();
        for (var i = 0; i < pending.Count; i++)
        {
            switch (states[i])
            {
                case CandidateState.Candidate:
                    candidates.Add(pending[i].Designer);
                    break;
                case CandidateState.NotOnMainBranch:
                    Keep(pending[i].Designer.MigrationId, $"full version is not on {mainBranch} yet");
                    break;
            }
        }

        var kept = reasons.Select(r => new KeptFile(r.Key, r.Value)).ToList();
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

        foreach (var file in files)
        {
            var real = ToRealPath(repository, workspace, file.Designer.Path);
            if (!File.Exists(real) || !File.ReadAllBytes(real).AsSpan().SequenceEqual(file.Original.ToBytes()))
            {
                throw TrimmerException.Precondition($"'{real}' changed while the tool was running. Nothing was written.");
            }
        }

        var manifest = TrimManifest.Load(Path.Combine(manifestDirectory, TrimManifest.FileName));
        var entries = await Concurrent.MapAsync(files, async (file, token) =>
            {
                var real = ToRealPath(repository, workspace, file.Designer.Path);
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
        foreach (var file in files)
        {
            file.Trimmed.Write(ToRealPath(repository, workspace, file.Designer.Path));
        }

        return manifest.Path;
    }

    internal static bool ContextMatches(string attributeTypeName, string contextFullName)
    {
        var name = attributeTypeName.Replace("global::", string.Empty, StringComparison.Ordinal);
        return string.Equals(name, contextFullName, StringComparison.Ordinal)
               || contextFullName.EndsWith("." + name, StringComparison.Ordinal);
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

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b),
            OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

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
