using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace MigrationTrimmer.Designers;

internal sealed record DeepTrimResult(string Text, IReadOnlyList<string> KeptEntities, IReadOnlyList<string> KeyOnlyEntities);

/// <summary>
/// Partial trimming that also trims inside the kept entities (plans/0003). Works on the
/// statements directly in each <c>modelBuilder.Entity("X", b =&gt; { ... })</c> lambda:
/// <list type="bullet">
/// <item>Entities mapped to a table the operations work on ("full" entities), their base types,
/// entities sharing those tables and entities without a table mapping are kept.</item>
/// <item>Entities a full entity names (foreign-key principals, join entities) and entities on
/// tables the operations name only as a foreign-key principal keep only their key: key and
/// alternate-key properties, <c>HasKey</c>, <c>HasAlternateKey</c>, table and hierarchy
/// mapping, and the properties those statements name.</item>
/// <item>A full entity keeps the properties whose columns the operations name (every
/// property when an operation needs every column), its key and alternate keys, the properties
/// its other kept statements name, and the indexes that cover a kept property. Seed data
/// (<c>HasData</c>) never stays: data operations carry their values and read only the
/// columns from the model.</item>
/// <item><c>Navigation("X")</c> statements stay only while a kept statement defines X.</item>
/// </list>
/// Owned types and anything nested deeper are kept or removed with their statement.
/// <para>
/// Why keys, covering indexes and named columns are what SQL generation reads from the model
/// (dotnet/efcore release/11.0): MigrationsSqlGenerator.GetColumnType looks at the keys,
/// foreign keys and indexes that contain the column, and GetPropertyMappings needs a property
/// for every column of a data operation (src/EFCore.Relational/Migrations/MigrationsSqlGenerator.cs);
/// SqlServerMigrationsSqlGenerator.Generate(AlterColumnOperation) drops and creates again the
/// indexes on the column (src/EFCore.SqlServer/Migrations/SqlServerMigrationsSqlGenerator.cs).
/// Designer files declare a property as <c>var x = b.Property(...)</c> when a provider call
/// such as <c>UseIdentityColumn(x)</c> follows (CSharpSnapshotGenerator.GenerateProperty and
/// AppendChainedBuilderHeader, src/EFCore.Design/Migrations/Design/CSharpSnapshotGenerator.cs).
/// </para>
/// <para>This only proposes a file; the SQL comparison decides whether it is kept.</para>
/// </summary>
internal static class DeepTrimmer
{
    private static readonly HashSet<string> TableMethods = new(StringComparer.Ordinal) { "ToTable", "SplitToTable" };
    private static readonly HashSet<string> NavigationDefiningMethods = new(StringComparer.Ordinal) { "HasOne", "HasMany", "OwnsOne", "OwnsMany" };

    /// <summary>Statements a key-only entity keeps (with the properties they name).</summary>
    private static readonly HashSet<string> KeyOnlyMethods = new(StringComparer.Ordinal)
    {
        "HasKey", "HasAlternateKey", "ToTable", "SplitToTable", "ToView", "ToFunction", "ToSqlQuery",
        "HasBaseType", "HasDiscriminator", "UseTphMappingStrategy", "UseTptMappingStrategy", "UseTpcMappingStrategy",
    };

    /// <summary>Returns null when nothing can be removed or the file is not in the expected shape.</summary>
    public static DeepTrimResult? Trim(string text, ModelNeeds needs)
    {
        try
        {
            return TrimCore(text, needs);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return null; // An unexpected shape: the caller falls back to a plainer version.
        }
    }

    private static DeepTrimResult? TrimCore(string text, ModelNeeds needs)
    {
        var source = SourceText.From(text);
        var root = CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();
        var methods = DesignerRewriter.FindBuildTargetModel(root).ToList();
        if (methods.Count != 1)
        {
            return null;
        }

        var modelBuilder = methods[0].ParameterList.Parameters[0].Identifier.ValueText;
        var statements = new List<EntityStatement>();
        foreach (var statement in methods[0].Body!.Statements.OfType<ExpressionStatementSyntax>())
        {
            if (!DesignerRewriter.IsEntityStatement(statement, modelBuilder))
            {
                continue;
            }

            if (PartialTrimmer.EntityName(statement, modelBuilder) is not { } name
                || PartialTrimmer.LambdaBody(statement, modelBuilder) is not ({ } body, { } parameter))
            {
                return null; // Entity(typeof(X)), a computed name or no lambda: not something to reason about.
            }

            statements.Add(new EntityStatement(name, statement, body, Units(body, parameter)));
        }

        var model = Analyse(statements);
        var full = FullEntities(model, needs);
        var keyOnly = KeyOnlyEntities(model, needs, full);
        if (full.Count + keyOnly.Count == 0)
        {
            return null; // Same as a whole-file trim.
        }

        var keptUnits = new HashSet<Unit>();
        foreach (var entity in full)
        {
            keptUnits.UnionWith(FullEntityUnits(model, entity, needs));
        }

        foreach (var entity in keyOnly)
        {
            keptUnits.UnionWith(KeyOnlyUnits(model, entity));
        }

        // Navigations stay only while a kept statement defines them.
        var defined = DefinedNavigations(statements, keptUnits);
        foreach (var statement in statements)
        {
            foreach (var unit in statement.Units)
            {
                if (unit.Method == "Navigation" && keptUnits.Contains(unit)
                    && unit.FirstLiteral is { } navigation && !defined.Contains((statement.Entity, navigation)))
                {
                    keptUnits.Remove(unit);
                }
            }
        }

        var spans = new List<TextSpan>();
        foreach (var statement in statements)
        {
            var kept = statement.Units.Where(keptUnits.Contains).ToList();
            var entityKept = full.Contains(statement.Entity) || keyOnly.Contains(statement.Entity);
            if (kept.Count == statement.Units.Count && (entityKept || statement.Units.Count > 0))
            {
                continue;
            }

            if (kept.Count == 0)
            {
                if (statement.Syntax.Expression != PartialTrimmer.RootEntityInvocation(statement.Syntax, modelBuilder)
                    || !TryAddRemoval(source, statement.Syntax, spans, removeFollowingBlank: false))
                {
                    return null;
                }

                continue;
            }

            var removed = statement.Units.Where(u => !keptUnits.Contains(u)).SelectMany(u => u.Statements).ToHashSet();
            var allBeforeRemoved = true;
            foreach (var inner in statement.Body.Statements)
            {
                if (!removed.Contains(inner))
                {
                    allBeforeRemoved = false;
                    continue;
                }

                if (!TryAddRemoval(source, inner, spans, removeFollowingBlank: allBeforeRemoved))
                {
                    return null;
                }
            }
        }

        // Key-only entities keep their key properties bare: b.Property<int>("Id"); without
        // facets, value generation or provider calls.
        var replacements = new List<TextChange>();
        foreach (var unit in keyOnly.SelectMany(e => model.UnitsOf[e]).Where(u => u.Method == "Property" && keptUnits.Contains(u)))
        {
            if (unit.RootCall is not { } call || unit.Statements[0] is not { } first)
            {
                continue;
            }

            var bare = call.WithoutTrivia().ToFullString() + ";";
            if (unit.Statements.Count == 1 && first.WithoutTrivia().ToFullString() == bare)
            {
                continue;
            }

            replacements.Add(new TextChange(first.Span, bare));
            foreach (var following in unit.Statements.Skip(1))
            {
                if (!TryAddRemoval(source, following, spans, removeFollowingBlank: false))
                {
                    return null;
                }
            }
        }

        if (spans.Count == 0 && replacements.Count == 0)
        {
            return null;
        }

        var trimmed = source.WithChanges(Merge(spans).Select(s => new TextChange(s, string.Empty)).Concat(replacements)).ToString();
        if (CSharpSyntaxTree.ParseText(trimmed).GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error))
        {
            return null;
        }

        return new DeepTrimResult(
            trimmed,
            full.Order(StringComparer.Ordinal).ToList(),
            keyOnly.Order(StringComparer.Ordinal).ToList());
    }

    /// <summary>
    /// One configuration call in an entity lambda, with the statements that belong to it: a
    /// <c>var x = b.Property(...)</c> declaration is followed by calls that take <c>x</c>.
    /// </summary>
    private sealed class Unit(StatementSyntax first, string? method, InvocationExpressionSyntax? rootCall)
    {
        public List<StatementSyntax> Statements { get; } = [first];

        /// <summary>The method called on the lambda parameter (<c>Property</c>, <c>HasKey</c>, ...); null for other statements.</summary>
        public string? Method { get; } = method;

        public string? FirstLiteral { get; } = rootCall is null ? null : PartialTrimmer.FirstStringArgument(rootCall);

        /// <summary>The call on the lambda parameter that starts the unit's chain.</summary>
        public InvocationExpressionSyntax? RootCall { get; } = rootCall;

        /// <summary>String literals and anonymous-object member names (seed data) in the unit.</summary>
        public HashSet<string> Names { get; } = new(StringComparer.Ordinal);

        public string? ColumnName { get; set; }
    }

    private sealed record EntityStatement(string Entity, ExpressionStatementSyntax Syntax, BlockSyntax Body, IReadOnlyList<Unit> Units);

    private sealed class Model
    {
        public Dictionary<string, List<Unit>> UnitsOf { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, HashSet<string>> TablesOf { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, string> BaseOf { get; } = new(StringComparer.Ordinal);

        /// <summary>Other entities a statement of the entity names.</summary>
        public Dictionary<string, HashSet<string>> References { get; } = new(StringComparer.Ordinal);

        public IEnumerable<string> Entities => UnitsOf.Keys;

        /// <summary>The entity's tables, or those of its nearest base type that has one.</summary>
        public HashSet<string> MappedTables(string entity)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var current = entity;
            while (TablesOf[current].Count == 0 && BaseOf.TryGetValue(current, out var baseType) && seen.Add(current))
            {
                current = baseType;
            }

            return TablesOf[current];
        }

        public IEnumerable<string> Properties(string entity) =>
            UnitsOf[entity].Where(u => u.Method == "Property" && u.FirstLiteral is not null).Select(u => u.FirstLiteral!);
    }

    private static List<Unit> Units(BlockSyntax body, string parameter)
    {
        var units = new List<Unit>();
        var variables = new Dictionary<string, Unit>(StringComparer.Ordinal);
        foreach (var statement in body.Statements)
        {
            var expression = statement switch
            {
                ExpressionStatementSyntax e => e.Expression,
                LocalDeclarationStatementSyntax { Declaration.Variables: [{ Initializer.Value: var value }] } => value,
                _ => null,
            };
            var (method, rootCall) = expression is null ? (null, null) : RootCall(expression, parameter);

            // EF Core 6 to 10 write a provider call as its own statement that repeats the
            // builder expression: SqlServerPropertyBuilderExtensions.UseIdentityColumn(b.Property<int>("Id")).
            // It belongs to the unit that configures the same builder.
            Unit? sameBuilder = null;
            if (method is null && TypeQualifiedReceiver(expression, parameter) is var (receiverMethod, receiverCall))
            {
                var key = Text(receiverCall);
                sameBuilder = units.LastOrDefault(u => u.Method == receiverMethod && u.RootCall is { } call && Text(call) == key);
                (method, rootCall) = sameBuilder is null ? (receiverMethod, receiverCall) : (null, null);
            }

            var owner = sameBuilder ?? (method is null
                ? statement.DescendantNodes().OfType<IdentifierNameSyntax>()
                    .Select(i => variables.GetValueOrDefault(i.Identifier.ValueText))
                    .FirstOrDefault(u => u is not null)
                : null);
            if (owner is not null)
            {
                owner.Statements.Add(statement);
                AddNames(owner, statement);
                continue;
            }

            var unit = new Unit(statement, method, rootCall);
            AddNames(unit, statement);
            if (statement is LocalDeclarationStatementSyntax local)
            {
                foreach (var variable in local.Declaration.Variables)
                {
                    variables[variable.Identifier.ValueText] = unit;
                }
            }

            units.Add(unit);
        }

        return units;
    }

    /// <summary>
    /// For a static call whose first argument is a builder expression on <paramref name="parameter"/>
    /// (<c>X.M(b.Property&lt;int&gt;("Id"), ...)</c>), the method and call of that builder. The form
    /// comes from CSharpSnapshotGenerator.GenerateAnnotations, which writes calls declared outside
    /// EF Core Relational as type-qualified calls on the builder expression (dotnet/efcore v6.0.0
    /// to v10.0.0, src/EFCore.Design/Migrations/Design/CSharpSnapshotGenerator.cs). EF Core 11
    /// declares a local instead (release/11.0, same file, CSharpSnapshotGenerator.AppendChainedBuilderHeader);
    /// only files written by older tools have this form.
    /// </summary>
    private static (string Method, InvocationExpressionSyntax Call)? TypeQualifiedReceiver(ExpressionSyntax? expression, string parameter) =>
        expression is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax, ArgumentList.Arguments: [var first, ..] }
        && first.Expression is InvocationExpressionSyntax argument
        && RootCall(argument, parameter) is ({ } method, { } call)
        && call == argument
            ? (method, call)
            : null;

    private static string Text(SyntaxNode node) => string.Concat(node.DescendantTokens().Select(t => t.Text));

    /// <summary>The first method called on <paramref name="parameter"/> in a call chain, and that call.</summary>
    private static (string? Method, InvocationExpressionSyntax? Call) RootCall(ExpressionSyntax expression, string parameter)
    {
        var current = expression;
        while (current is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access } invocation)
        {
            if (access.Expression is IdentifierNameSyntax receiver)
            {
                return receiver.Identifier.ValueText == parameter
                    ? (access.Name.Identifier.ValueText, invocation)
                    : (null, null);
            }

            current = access.Expression;
        }

        return (null, null);
    }

    private static void AddNames(Unit unit, SyntaxNode statement)
    {
        foreach (var node in statement.DescendantNodes())
        {
            switch (node)
            {
                case LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.StringLiteralExpression):
                    unit.Names.Add(literal.Token.ValueText);
                    break;
                case AnonymousObjectMemberDeclaratorSyntax { NameEquals: { } nameEquals }:
                    unit.Names.Add(nameEquals.Name.Identifier.ValueText);
                    break;
                case InvocationExpressionSyntax invocation
                    when PartialTrimmer.MethodName(invocation) == "HasColumnName"
                         && PartialTrimmer.FirstStringArgument(invocation) is { } column:
                    unit.ColumnName ??= column;
                    break;
            }
        }
    }

    private static Model Analyse(IReadOnlyList<EntityStatement> statements)
    {
        var model = new Model();
        foreach (var statement in statements)
        {
            if (!model.UnitsOf.TryGetValue(statement.Entity, out var units))
            {
                model.UnitsOf[statement.Entity] = units = [];
                model.TablesOf[statement.Entity] = new HashSet<string>(StringComparer.Ordinal);
                model.References[statement.Entity] = new HashSet<string>(StringComparer.Ordinal);
            }

            units.AddRange(statement.Units);
            foreach (var invocation in statement.Syntax.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                var method = PartialTrimmer.MethodName(invocation);
                if (method is not null && TableMethods.Contains(method) && PartialTrimmer.FirstStringArgument(invocation) is { } table)
                {
                    model.TablesOf[statement.Entity].Add(table);
                }
            }
        }

        foreach (var (entity, units) in model.UnitsOf)
        {
            foreach (var unit in units)
            {
                if (unit.Method == "HasBaseType" && unit.FirstLiteral is { } baseType && model.UnitsOf.ContainsKey(baseType))
                {
                    model.BaseOf[entity] = baseType;
                }

                model.References[entity].UnionWith(unit.Names.Where(n => n != entity && model.UnitsOf.ContainsKey(n)));
            }
        }

        return model;
    }

    /// <summary>
    /// Entities mapped to a table the operations work on (not only as a principal), their base
    /// types, entities sharing a table with them, and entities without any table mapping.
    /// </summary>
    private static HashSet<string> FullEntities(Model model, ModelNeeds needs)
    {
        var full = model.Entities
            .Where(e => model.MappedTables(e) is var tables
                        && (tables.Count == 0
                            || tables.Any(t => needs.Tables.TryGetValue(t, out var need) && !need.PrincipalOnly)))
            .ToHashSet(StringComparer.Ordinal);

        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var entity in model.Entities.Where(e => !full.Contains(e)))
            {
                var needed = full.Any(f => model.BaseOf.GetValueOrDefault(f) == entity)
                             || full.Any(f => model.MappedTables(f).Overlaps(model.MappedTables(entity)));
                if (needed)
                {
                    full.Add(entity);
                    changed = true;
                }
            }
        }

        return full;
    }

    /// <summary>
    /// Entities that a full entity names, entities on tables the operations name only as a
    /// foreign-key principal, and the base types of those.
    /// </summary>
    private static HashSet<string> KeyOnlyEntities(Model model, ModelNeeds needs, HashSet<string> full)
    {
        var keyOnly = full.SelectMany(f => model.References[f])
            .Concat(model.Entities.Where(e => model.MappedTables(e).Any(t => needs.Tables.ContainsKey(t))))
            .Where(e => !full.Contains(e))
            .ToHashSet(StringComparer.Ordinal);

        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var entity in keyOnly.ToList())
            {
                if (model.BaseOf.TryGetValue(entity, out var baseType) && !full.Contains(baseType) && keyOnly.Add(baseType))
                {
                    changed = true;
                }
            }
        }

        return keyOnly;
    }

    private static IEnumerable<Unit> FullEntityUnits(Model model, string entity, ModelNeeds needs)
    {
        var units = model.UnitsOf[entity];
        var properties = model.Properties(entity).ToHashSet(StringComparer.Ordinal);
        var tables = model.MappedTables(entity);
        var tableNeeds = tables.Select(t => needs.Tables.GetValueOrDefault(t)).OfType<TableNeed>().ToList();
        var unmapped = tables.Count == 0;

        HashSet<string> keptProperties;
        if (unmapped || tableNeeds.Any(n => n.Columns is null))
        {
            keptProperties = new HashSet<string>(properties, StringComparer.Ordinal);
        }
        else
        {
            var columns = tableNeeds.SelectMany(n => n.Columns!).ToHashSet(StringComparer.Ordinal);
            keptProperties = units
                .Where(u => u.Method == "Property" && u.FirstLiteral is not null
                            && (columns.Contains(u.FirstLiteral) || (u.ColumnName is not null && columns.Contains(u.ColumnName))))
                .Select(u => u.FirstLiteral!)
                .ToHashSet(StringComparer.Ordinal);
            keptProperties.UnionWith(units.Where(u => u.Method == "HasKey").SelectMany(u => u.Names).Where(properties.Contains));
        }

        bool Kept(Unit unit) => unit.Method switch
        {
            "Property" => unit.FirstLiteral is null || keptProperties.Contains(unit.FirstLiteral),
            "HasData" => false,
            "HasIndex" => unit.Names.Overlaps(keptProperties),
            _ => true,
        };

        // Kept statements keep the properties they name (foreign keys, discriminators, indexes, seed data).
        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var unit in units.Where(u => u.Method != "Property" && Kept(u)))
            {
                foreach (var name in unit.Names.Where(properties.Contains))
                {
                    changed |= keptProperties.Add(name);
                }
            }
        }

        return units.Where(Kept);
    }

    private static IEnumerable<Unit> KeyOnlyUnits(Model model, string entity)
    {
        var units = model.UnitsOf[entity];
        var properties = model.Properties(entity).ToHashSet(StringComparer.Ordinal);
        var structural = units
            .Where(u => u.Method is not null && KeyOnlyMethods.Contains(u.Method))
            .Where(u => !TableMethods.Contains(u.Method!) || u.FirstLiteral is not null) // not b.ToTable(t => ...)
            .ToList();
        var keptProperties = structural.SelectMany(u => u.Names).Where(properties.Contains).ToHashSet(StringComparer.Ordinal);
        return structural
            .Concat(units.Where(u => u.Method == "Property" && u.FirstLiteral is not null && keptProperties.Contains(u.FirstLiteral)))
            .Concat(units.Where(u => u.Method == "Navigation")); // decided once all statements are known
    }

    /// <summary>(entity, navigation) pairs that the kept statements define.</summary>
    private static HashSet<(string Entity, string Navigation)> DefinedNavigations(
        IEnumerable<EntityStatement> statements, HashSet<Unit> keptUnits)
    {
        var defined = new HashSet<(string, string)>();
        foreach (var statement in statements)
        {
            foreach (var unit in statement.Units.Where(keptUnits.Contains))
            {
                foreach (var invocation in unit.Statements.SelectMany(s => s.DescendantNodesAndSelf()).OfType<InvocationExpressionSyntax>())
                {
                    var method = PartialTrimmer.MethodName(invocation);
                    if (method is null || !NavigationDefiningMethods.Contains(method))
                    {
                        continue;
                    }

                    var arguments = invocation.ArgumentList.Arguments;
                    var target = PartialTrimmer.FirstStringArgument(invocation);
                    if (arguments.Count >= 2 && PartialTrimmer.StringValue(arguments[1].Expression) is { } navigation)
                    {
                        defined.Add((statement.Entity, navigation));
                    }

                    // HasOne("Target", ...).WithMany("Inverse") defines Target.Inverse.
                    if (target is not null
                        && invocation.Parent is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "WithOne" or "WithMany" } access
                        && access.Parent is InvocationExpressionSyntax inverse
                        && PartialTrimmer.FirstStringArgument(inverse) is { } inverseName)
                    {
                        defined.Add((target, inverseName));
                    }
                }
            }
        }

        return defined;
    }

    /// <summary>
    /// Adds the removal span of a statement (its lines and the blank line before it). When no
    /// kept statement comes before it in its block, the blank line after it goes too, so the
    /// block does not start with a blank line.
    /// </summary>
    private static bool TryAddRemoval(SourceText source, StatementSyntax statement, List<TextSpan> spans, bool removeFollowingBlank)
    {
        if (!DesignerRewriter.TryGetRemovalSpan(source, statement, out var span))
        {
            return false;
        }

        if (removeFollowingBlank && span.End < source.Length)
        {
            var next = source.Lines.GetLineFromPosition(span.End);
            if (string.IsNullOrWhiteSpace(source.ToString(next.Span)) && next.EndIncludingLineBreak < source.Length)
            {
                span = TextSpan.FromBounds(span.Start, next.EndIncludingLineBreak);
            }
        }

        spans.Add(span);
        return true;
    }

    private static IEnumerable<TextSpan> Merge(List<TextSpan> spans)
    {
        TextSpan? current = null;
        foreach (var span in spans.OrderBy(s => s.Start))
        {
            if (current is { } open && span.Start <= open.End)
            {
                current = TextSpan.FromBounds(open.Start, Math.Max(open.End, span.End));
                continue;
            }

            if (current is { } done)
            {
                yield return done;
            }

            current = span;
        }

        if (current is { } last)
        {
            yield return last;
        }
    }
}
