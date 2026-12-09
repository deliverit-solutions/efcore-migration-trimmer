using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace MigrationTrimmer.Designers;

/// <summary>
/// The trimmed text. <paramref name="KeptStatements"/> counts entity statements that could not
/// be removed safely (a comment, directive or other code on their lines).
/// </summary>
internal sealed record TrimResult(string Text, int RemovedStatements, int KeptStatements = 0);

/// <summary>
/// Removes the <c>modelBuilder.Entity(...)</c> statements from <c>BuildTargetModel</c>.
/// Everything else stays as it was: attributes, the class, the method, <c>#pragma</c> lines and
/// model-level calls (annotations, sequences, extensions). Removal is done on the source text,
/// line by line, so the rest of the file keeps its exact formatting and line endings.
/// </summary>
internal static class DesignerRewriter
{
    public static TrimResult Trim(string text)
    {
        var source = SourceText.From(text);
        var root = CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();
        var changes = new List<TextChange>();
        var kept = 0;

        foreach (var method in FindBuildTargetModel(root))
        {
            var parameter = method.ParameterList.Parameters[0].Identifier.ValueText;
            foreach (var statement in method.Body!.Statements.OfType<ExpressionStatementSyntax>().Where(s => IsEntityStatement(s, parameter)))
            {
                if (TryGetRemovalSpan(source, statement, out var span))
                {
                    changes.Add(new TextChange(span, string.Empty));
                }
                else
                {
                    kept++;
                }
            }
        }

        if (changes.Count == 0)
        {
            return new TrimResult(text, 0, kept);
        }

        var trimmed = source.WithChanges(changes).ToString();
        var errors = CSharpSyntaxTree.ParseText(trimmed).GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToList();
        if (errors.Count > 0)
        {
            // Never hand back a file that does not parse; the caller keeps the original.
            throw new InvalidOperationException("Trimming produced invalid C#: " + errors[0].GetMessage(System.Globalization.CultureInfo.InvariantCulture));
        }

        return new TrimResult(trimmed, changes.Count, kept);
    }

    /// <summary>Number of entity statements the file still has.</summary>
    public static int CountEntityStatements(string text)
    {
        var root = CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot();
        return FindBuildTargetModel(root).Sum(method =>
        {
            var parameter = method.ParameterList.Parameters[0].Identifier.ValueText;
            return method.Body!.Statements.OfType<ExpressionStatementSyntax>().Count(s => IsEntityStatement(s, parameter));
        });
    }

    /// <summary>
    /// True when <paramref name="current"/> is <paramref name="full"/> with entity statements, or
    /// statements inside an entity statement's lambda, removed: the full file, a whole-file trim
    /// or a partial trim of it. Every entity statement of the current file must match its own
    /// statement of the full file: the same text outside the lambda body, and body statements
    /// that all appear in the full statement's body. Statements are compared token by token, so
    /// only whitespace and line breaks between tokens are ignored, never the text inside a literal.
    /// </summary>
    public static bool IsTrimOf(string current, string full)
    {
        var available = EntityStatementShapes(full).ToList();
        var used = new bool[available.Count];
        foreach (var shape in EntityStatementShapes(current).OrderByDescending(s => s.Body.Count))
        {
            var match = -1;
            for (var i = 0; i < available.Count && match < 0; i++)
            {
                if (!used[i] && available[i].Shell == shape.Shell && IsSubMultiset(shape.Body, available[i].Body, available[i].Bare))
                {
                    match = i;
                }
            }

            if (match < 0)
            {
                return false;
            }

            used[match] = true;
        }

        return true;
    }

    /// <summary>
    /// An entity statement: its text without the lambda body, its body statements, and for each
    /// body statement that configures a property, the bare form a key-only entity keeps
    /// (<c>b.Property&lt;int&gt;("Id");</c>), else null.
    /// </summary>
    private sealed record StatementShape(string Shell, IReadOnlyList<string> Body, IReadOnlyList<string?> Bare);

    private static IEnumerable<StatementShape> EntityStatementShapes(string text)
    {
        var root = CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot();
        foreach (var method in FindBuildTargetModel(root))
        {
            var parameter = method.ParameterList.Parameters[0].Identifier.ValueText;
            foreach (var statement in method.Body!.Statements.OfType<ExpressionStatementSyntax>().Where(s => IsEntityStatement(s, parameter)))
            {
                var body = PartialTrimmer.LambdaBody(statement, parameter).Body;
                if (body is null)
                {
                    yield return new StatementShape(Tokens(statement), [], []);
                    continue;
                }

                var lambdaParameter = PartialTrimmer.LambdaBody(statement, parameter).Parameter;
                var shell = statement.RemoveNodes(body.Statements, SyntaxRemoveOptions.KeepNoTrivia)!;
                yield return new StatementShape(
                    Tokens(shell),
                    body.Statements.Select(Tokens).ToList(),
                    body.Statements.Select(s => BarePropertyTokens(s, lambdaParameter)).ToList());
            }
        }

    }

    private static string Tokens(SyntaxNode node) => string.Join('\u0001', node.DescendantTokens().Select(t => t.Text));

    /// <summary>The tokens of <c>b.Property&lt;T&gt;("X");</c> for a statement that starts with that call.</summary>
    private static string? BarePropertyTokens(StatementSyntax statement, string? parameter)
    {
        var expression = statement switch
        {
            ExpressionStatementSyntax e => e.Expression,
            LocalDeclarationStatementSyntax { Declaration.Variables: [{ Initializer.Value: var value }] } => value,
            _ => null,
        };
        while (expression is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access } invocation)
        {
            if (access.Expression is IdentifierNameSyntax receiver)
            {
                return receiver.Identifier.ValueText == parameter && access.Name.Identifier.ValueText == "Property"
                    ? Tokens(invocation) + "\u0001;"
                    : null;
            }

            expression = access.Expression;
        }

        return null;
    }

    /// <summary>Every key of <paramref name="subset"/> is a distinct statement of the set, or the bare form of one.</summary>
    private static bool IsSubMultiset(IReadOnlyList<string> subset, IReadOnlyList<string> set, IReadOnlyList<string?> bare)
    {
        var used = new bool[set.Count];
        foreach (var key in subset)
        {
            var match = -1;
            for (var i = 0; i < set.Count && match < 0; i++)
            {
                if (!used[i] && string.Equals(set[i], key, StringComparison.Ordinal))
                {
                    match = i;
                }
            }

            for (var i = 0; i < set.Count && match < 0; i++)
            {
                if (!used[i] && string.Equals(bare[i], key, StringComparison.Ordinal))
                {
                    match = i;
                }
            }

            if (match < 0)
            {
                return false;
            }

            used[match] = true;
        }

        return true;
    }

    internal static IEnumerable<MethodDeclarationSyntax> FindBuildTargetModel(SyntaxNode root) =>
        root.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Where(m => m.Identifier.ValueText == "BuildTargetModel"
                        && m.Modifiers.Any(SyntaxKind.OverrideKeyword)
                        && m.ParameterList.Parameters.Count == 1
                        && m.Body is not null);

    /// <summary>
    /// True for <c>modelBuilder.Entity(...)</c> and chains that start with it, such as
    /// <c>modelBuilder.Entity("X").ToTable("Y")</c>.
    /// </summary>
    internal static bool IsEntityStatement(ExpressionStatementSyntax statement, string parameterName)
    {
        ExpressionSyntax current = statement.Expression;
        while (current is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access })
        {
            if (access.Expression is IdentifierNameSyntax receiver)
            {
                return receiver.Identifier.ValueText == parameterName && access.Name.Identifier.ValueText == "Entity";
            }

            current = access.Expression;
        }

        return false;
    }

    /// <summary>
    /// The whole lines of the statement, plus one blank line before it. Statements that share a
    /// line with other code, or carry comments or directives in front, are left alone.
    /// </summary>
    internal static bool TryGetRemovalSpan(SourceText source, StatementSyntax statement, out TextSpan span)
    {
        span = default;
        var first = statement.GetFirstToken();
        var last = statement.GetLastToken();

        if (first.LeadingTrivia.Any(t => !t.IsKind(SyntaxKind.WhitespaceTrivia) && !t.IsKind(SyntaxKind.EndOfLineTrivia)))
        {
            return false;
        }

        var startLine = source.Lines.GetLineFromPosition(first.SpanStart);
        var endLine = source.Lines.GetLineFromPosition(last.Span.End);
        if (!IsBlank(source, TextSpan.FromBounds(startLine.Start, first.SpanStart))
            || !IsBlank(source, TextSpan.FromBounds(last.Span.End, endLine.End)))
        {
            return false;
        }

        var start = startLine.Start;
        if (startLine.LineNumber > 0)
        {
            var previous = source.Lines[startLine.LineNumber - 1];
            if (IsBlank(source, previous.Span))
            {
                start = previous.Start;
            }
        }

        span = TextSpan.FromBounds(start, endLine.EndIncludingLineBreak);
        return true;
    }

    private static bool IsBlank(SourceText source, TextSpan span)
    {
        for (var i = span.Start; i < span.End; i++)
        {
            if (!char.IsWhiteSpace(source[i]))
            {
                return false;
            }
        }

        return true;
    }
}
