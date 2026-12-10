using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace MigrationTrimmer.Designers;

internal sealed record PartialTrimResult(string Text, int RemovedStatements, IReadOnlyList<string> KeptEntities);

/// <summary>
/// Keeps only the entities a migration's SQL can need and removes the other
/// <c>modelBuilder.Entity(...)</c> statements from <c>BuildTargetModel</c>.
/// <para>
/// The kept set starts with the entities mapped to the given tables (the tables of Up(N) and
/// Down(N+1), whose SQL is generated with this model) and grows until it is closed: entities
/// named in a kept entity's statements (foreign-key principals, base types, join entities),
/// derived types of a kept base type, entities that share a table with a kept entity, and
/// entities without a table mapping (always kept). Top-level <c>Navigation("...")</c> calls
/// whose relationship was removed with its entity are removed too.
/// </para>
/// <para>This only proposes a file; the SQL comparison decides whether it is kept.</para>
/// </summary>
internal static class PartialTrimmer
{
    private static readonly HashSet<string> TableMethods = new(StringComparer.Ordinal) { "ToTable", "SplitToTable" };
    private static readonly HashSet<string> NavigationDefiningMethods = new(StringComparer.Ordinal) { "HasOne", "HasMany", "OwnsOne", "OwnsMany" };

    /// <summary>Returns null when nothing can be removed or the file is not in the expected shape.</summary>
    public static PartialTrimResult? Trim(string text, IReadOnlyCollection<string> tables)
    {
        try
        {
            return TrimCore(text, tables);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return null; // An unexpected shape: keep the full file.
        }
    }

    private static PartialTrimResult? TrimCore(string text, IReadOnlyCollection<string> tables)
    {
        var source = SourceText.From(text);
        var root = CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();
        var methods = DesignerRewriter.FindBuildTargetModel(root).ToList();
        if (methods.Count != 1)
        {
            return null;
        }

        var parameter = methods[0].ParameterList.Parameters[0].Identifier.ValueText;
        var statements = new List<EntityStatement>();
        foreach (var statement in methods[0].Body!.Statements.OfType<ExpressionStatementSyntax>())
        {
            if (!DesignerRewriter.IsEntityStatement(statement, parameter))
            {
                continue;
            }

            var name = EntityName(statement, parameter);
            if (name is null)
            {
                return null; // Entity(typeof(X)) or a computed name: not something to reason about.
            }

            statements.Add(new EntityStatement(name, statement));
        }

        var entities = statements.Select(s => s.Entity).ToHashSet(StringComparer.Ordinal);
        var kept = KeptEntities(statements, entities, tables.ToHashSet(StringComparer.Ordinal));
        if (kept.Count == entities.Count || kept.Count == 0)
        {
            return null; // Nothing to remove, or the same as a whole-file trim.
        }

        var definedNavigations = DefinedNavigations(statements.Where(s => kept.Contains(s.Entity)));
        var changes = new List<TextChange>();
        var removedStatements = 0;
        foreach (var statement in statements)
        {
            if (!kept.Contains(statement.Entity))
            {
                if (!TryAddRemoval(source, statement.Syntax, changes))
                {
                    return null; // A statement we may not touch refers to an entity we drop.
                }

                removedStatements++;
                continue;
            }

            var navigations = TopLevelNavigations(statement.Syntax, parameter)
                .Where(n => !definedNavigations.Contains((statement.Entity, n.Name)))
                .ToList();
            if (navigations.Count == 0)
            {
                continue;
            }

            if (navigations.Count == BodyStatementCount(statement.Syntax)
                && statement.Syntax.Expression == RootEntityInvocation(statement.Syntax, parameter))
            {
                // Nothing but stale navigations: the whole statement goes.
                if (!TryAddRemoval(source, statement.Syntax, changes))
                {
                    return null;
                }

                removedStatements++;
                continue;
            }

            foreach (var navigation in navigations)
            {
                if (!TryAddRemoval(source, navigation.Statement, changes))
                {
                    return null;
                }
            }
        }

        var trimmed = source.WithChanges(changes).ToString();
        if (CSharpSyntaxTree.ParseText(trimmed).GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error))
        {
            return null;
        }

        return new PartialTrimResult(trimmed, removedStatements, kept.Order(StringComparer.Ordinal).ToList());
    }

    private sealed record EntityStatement(string Entity, ExpressionStatementSyntax Syntax);

    private sealed record Navigation(string Name, ExpressionStatementSyntax Statement);

    private static HashSet<string> KeptEntities(
        IReadOnlyList<EntityStatement> statements, HashSet<string> entities, HashSet<string> tables)
    {
        var tablesOf = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var references = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var baseOf = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entity in entities)
        {
            tablesOf[entity] = new HashSet<string>(StringComparer.Ordinal);
            references[entity] = new HashSet<string>(StringComparer.Ordinal);
        }

        foreach (var (entity, syntax) in statements)
        {
            foreach (var invocation in syntax.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                var method = MethodName(invocation);
                if (method is not null && TableMethods.Contains(method) && FirstStringArgument(invocation) is { } table)
                {
                    tablesOf[entity].Add(table);
                }

                if (method == "HasBaseType" && FirstStringArgument(invocation) is { } baseType && entities.Contains(baseType))
                {
                    baseOf[entity] = baseType;
                }
            }

            foreach (var literal in syntax.DescendantNodes().OfType<LiteralExpressionSyntax>())
            {
                if (literal.IsKind(SyntaxKind.StringLiteralExpression)
                    && literal.Token.ValueText is var name
                    && entities.Contains(name)
                    && name != entity)
                {
                    references[entity].Add(name);
                }
            }
        }

        var kept = entities
            .Where(e => tablesOf[e].Overlaps(tables) || (tablesOf[e].Count == 0 && !baseOf.ContainsKey(e)))
            .ToHashSet(StringComparer.Ordinal);

        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var entity in entities)
            {
                if (kept.Contains(entity))
                {
                    continue;
                }

                var needed = kept.Any(k => references[k].Contains(entity))
                             || (baseOf.TryGetValue(entity, out var baseType) && kept.Contains(baseType))
                             || kept.Any(k => tablesOf[k].Overlaps(tablesOf[entity]));
                if (needed)
                {
                    kept.Add(entity);
                    changed = true;
                }
            }
        }

        return kept;
    }

    /// <summary>(entity, navigation) pairs that the kept statements define.</summary>
    private static HashSet<(string Entity, string Navigation)> DefinedNavigations(IEnumerable<EntityStatement> statements)
    {
        var defined = new HashSet<(string, string)>();
        foreach (var (entity, syntax) in statements)
        {
            foreach (var invocation in syntax.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                var method = MethodName(invocation);
                if (method is null || !NavigationDefiningMethods.Contains(method))
                {
                    continue;
                }

                var arguments = invocation.ArgumentList.Arguments;
                var target = FirstStringArgument(invocation);
                if (arguments.Count >= 2 && StringValue(arguments[1].Expression) is { } navigation)
                {
                    defined.Add((entity, navigation));
                }

                // HasOne("Target", ...).WithMany("Inverse") defines Target.Inverse.
                if (target is not null
                    && invocation.Parent is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "WithOne" or "WithMany" } access
                    && access.Parent is InvocationExpressionSyntax inverse
                    && FirstStringArgument(inverse) is { } inverseName)
                {
                    defined.Add((target, inverseName));
                }
            }
        }

        return defined;
    }

    /// <summary>
    /// <c>b.Navigation("X")</c> statements, also chained (<c>b.Navigation("X").IsRequired()</c>),
    /// directly in the statement's lambda body.
    /// </summary>
    private static IEnumerable<Navigation> TopLevelNavigations(ExpressionStatementSyntax statement, string modelBuilder)
    {
        if (LambdaBody(statement, modelBuilder) is not ({ } body, { } lambdaParameter))
        {
            yield break;
        }

        foreach (var inner in body.Statements.OfType<ExpressionStatementSyntax>())
        {
            if (NavigationName(inner, lambdaParameter) is { } name)
            {
                yield return new Navigation(name, inner);
            }
        }
    }

    /// <summary>
    /// The navigation name when the statement is <c>receiver.Navigation("X")</c>, possibly followed
    /// by more calls; any receiver identifier when <paramref name="receiver"/> is null.
    /// </summary>
    internal static string? NavigationName(ExpressionStatementSyntax statement, string? receiver)
    {
        ExpressionSyntax current = statement.Expression;
        while (current is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access } invocation)
        {
            if (access.Expression is IdentifierNameSyntax identifier)
            {
                return access.Name.Identifier.ValueText == "Navigation"
                       && (receiver is null || identifier.Identifier.ValueText == receiver)
                    ? FirstStringArgument(invocation)
                    : null;
            }

            current = access.Expression;
        }

        return null;
    }

    private static int BodyStatementCount(ExpressionStatementSyntax statement) =>
        LambdaBody(statement, null) is ({ } body, _) ? body.Statements.Count : -1;

    /// <summary>The block body and parameter name of the lambda passed to the root Entity(...) call.</summary>
    internal static (BlockSyntax? Body, string? Parameter) LambdaBody(ExpressionStatementSyntax statement, string? modelBuilder)
    {
        var entity = RootEntityInvocation(statement, modelBuilder);
        var lambda = entity?.ArgumentList.Arguments.Select(a => a.Expression).OfType<LambdaExpressionSyntax>().FirstOrDefault();
        return lambda switch
        {
            SimpleLambdaExpressionSyntax { Block: { } block } simple => (block, simple.Parameter.Identifier.ValueText),
            ParenthesizedLambdaExpressionSyntax { Block: { } block } parenthesized
                when parenthesized.ParameterList.Parameters.Count == 1 => (block, parenthesized.ParameterList.Parameters[0].Identifier.ValueText),
            _ => (null, null),
        };
    }

    internal static InvocationExpressionSyntax? RootEntityInvocation(ExpressionStatementSyntax statement, string? modelBuilder)
    {
        ExpressionSyntax current = statement.Expression;
        while (current is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access } invocation)
        {
            if (access.Expression is IdentifierNameSyntax receiver)
            {
                return access.Name.Identifier.ValueText == "Entity"
                       && (modelBuilder is null || receiver.Identifier.ValueText == modelBuilder)
                    ? invocation
                    : null;
            }

            current = access.Expression;
        }

        return null;
    }

    internal static string? EntityName(ExpressionStatementSyntax statement, string modelBuilder) =>
        RootEntityInvocation(statement, modelBuilder) is { } entity ? FirstStringArgument(entity) : null;

    internal static string? MethodName(InvocationExpressionSyntax invocation) => invocation.Expression switch
    {
        MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
        _ => null,
    };

    internal static string? FirstStringArgument(InvocationExpressionSyntax invocation) =>
        invocation.ArgumentList.Arguments.Count > 0 ? StringValue(invocation.ArgumentList.Arguments[0].Expression) : null;

    internal static string? StringValue(ExpressionSyntax expression) =>
        expression is LiteralExpressionSyntax literal && literal.IsKind(SyntaxKind.StringLiteralExpression)
            ? literal.Token.ValueText
            : null;

    private static bool TryAddRemoval(SourceText source, StatementSyntax statement, List<TextChange> changes)
    {
        if (!DesignerRewriter.TryGetRemovalSpan(source, statement, out var span))
        {
            return false;
        }

        changes.Add(new TextChange(span, string.Empty));
        return true;
    }
}
