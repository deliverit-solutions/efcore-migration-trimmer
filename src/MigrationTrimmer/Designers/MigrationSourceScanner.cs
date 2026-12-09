using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MigrationTrimmer.Infrastructure;

namespace MigrationTrimmer.Designers;

/// <summary>A file that holds <c>BuildTargetModel</c> for one migration.</summary>
internal sealed record DesignerFileInfo(string Path, string MigrationId, string? ContextName, string ClassFullName);

/// <summary>An Up/Down body that reads something outside the model (environment, configuration...).</summary>
internal sealed record EnvironmentDependency(string ClassFullName, string Reason);

/// <summary>Finds Designer files and environment-dependent migrations in a project's sources.</summary>
internal static class MigrationSourceScanner
{
    private static readonly string[] ExcludedDirectories = ["bin", "obj", ".git"];

    // Up/Down code that a SQL diff on one machine cannot prove. Matched on identifiers in the
    // syntax tree, never inside string literals.
    private static readonly Dictionary<string, string> EnvironmentIdentifiers = new(StringComparer.Ordinal)
    {
        ["ActiveProvider"] = "reads ActiveProvider",
        ["Environment"] = "reads the process environment",
        ["IConfiguration"] = "reads configuration",
        ["ConfigurationManager"] = "reads configuration",
        ["File"] = "reads files",
        ["Directory"] = "reads the file system",
        ["Random"] = "generates random values",
    };

    private static readonly Dictionary<string, string> EnvironmentMembers = new(StringComparer.Ordinal)
    {
        ["DateTime.Now"] = "uses the current time",
        ["DateTime.UtcNow"] = "uses the current time",
        ["DateTimeOffset.Now"] = "uses the current time",
        ["DateTimeOffset.UtcNow"] = "uses the current time",
        ["Guid.NewGuid"] = "generates random values",
    };

    /// <summary>The directory and all subdirectories, skipping bin, obj and .git, in a stable order.</summary>
    public static IEnumerable<string> EnumerateDirectories(string root)
    {
        var pending = new Stack<string>();
        pending.Push(Path.GetFullPath(root));
        while (pending.Count > 0)
        {
            var directory = pending.Pop();
            yield return directory;
            foreach (var child in Directory.EnumerateDirectories(directory).Order(StringComparer.Ordinal).Reverse())
            {
                if (!ExcludedDirectories.Contains(Path.GetFileName(child), StringComparer.OrdinalIgnoreCase))
                {
                    pending.Push(child);
                }
            }
        }
    }

    public static IEnumerable<string> EnumerateSourceFiles(string projectDirectory) =>
        EnumerateDirectories(projectDirectory)
            .SelectMany(d => Directory.EnumerateFiles(d, "*.cs").Order(StringComparer.Ordinal));

    public static (IReadOnlyList<DesignerFileInfo> Designers, IReadOnlyList<EnvironmentDependency> Dependencies) Scan(
        string projectDirectory)
    {
        // Files are parsed in parallel; the results keep the order of the files.
        var files = Concurrent.Map(EnumerateSourceFiles(projectDirectory).ToList(), ScanFile);
        return (files.SelectMany(f => f.Designers).ToList(), files.SelectMany(f => f.Dependencies).ToList());
    }

    private static (List<DesignerFileInfo> Designers, List<EnvironmentDependency> Dependencies) ScanFile(string file)
    {
        var designers = new List<DesignerFileInfo>();
        var dependencies = new List<EnvironmentDependency>();
        {
            var root = CSharpSyntaxTree.ParseText(SourceFile.Read(file).Text, path: file).GetCompilationUnitRoot();
            foreach (var type in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
            {
                var fullName = FullName(type);
                if (DesignerRewriter.FindBuildTargetModel(type).Any(m => m.Parent == type)
                    && FindAttributeArgument(type, "Migration") is { } id)
                {
                    designers.Add(new DesignerFileInfo(file, id, FindContextName(type), fullName));
                }

                foreach (var method in type.Members.OfType<MethodDeclarationSyntax>()
                             .Where(m => m.Identifier.ValueText is "Up" or "Down" && m.Modifiers.Any(SyntaxKind.OverrideKeyword)))
                {
                    var body = (SyntaxNode?)method.Body ?? method.ExpressionBody;
                    if (body is null)
                    {
                        continue;
                    }

                    if (FindEnvironmentDependency(body) is { } reason)
                    {
                        dependencies.Add(new EnvironmentDependency(fullName, $"{method.Identifier.ValueText}() {reason}"));
                    }
                }
            }
        }

        return (designers, dependencies);
    }

    internal static string? FindEnvironmentDependency(SyntaxNode body)
    {
        foreach (var node in body.DescendantNodes())
        {
            switch (node)
            {
                case MemberAccessExpressionSyntax access
                    when EnvironmentMembers.TryGetValue($"{access.Expression}.{access.Name.Identifier.ValueText}", out var reason):
                    return reason;
                case IdentifierNameSyntax identifier
                    when EnvironmentIdentifiers.TryGetValue(identifier.Identifier.ValueText, out var reason):
                    return reason;
            }
        }

        return null;
    }

    internal static string FullName(BaseTypeDeclarationSyntax type)
    {
        var parts = new Stack<string>();
        for (SyntaxNode? node = type; node is not null; node = node.Parent)
        {
            switch (node)
            {
                case BaseTypeDeclarationSyntax t:
                    parts.Push(t.Identifier.ValueText);
                    break;
                case BaseNamespaceDeclarationSyntax ns:
                    parts.Push(ns.Name.ToString());
                    break;
            }
        }

        return string.Join('.', parts);
    }

    private static string? FindAttributeArgument(ClassDeclarationSyntax type, string attributeName)
    {
        foreach (var attribute in type.AttributeLists.SelectMany(l => l.Attributes))
        {
            var name = attribute.Name.ToString();
            if ((name == attributeName || name == attributeName + "Attribute" || name.EndsWith("." + attributeName, StringComparison.Ordinal))
                && attribute.ArgumentList?.Arguments.FirstOrDefault()?.Expression is LiteralExpressionSyntax literal
                && literal.IsKind(SyntaxKind.StringLiteralExpression))
            {
                return literal.Token.ValueText;
            }
        }

        return null;
    }

    private static string? FindContextName(ClassDeclarationSyntax type)
    {
        foreach (var attribute in type.AttributeLists.SelectMany(l => l.Attributes))
        {
            var name = attribute.Name.ToString();
            if ((name is "DbContext" or "DbContextAttribute" || name.EndsWith(".DbContext", StringComparison.Ordinal))
                && attribute.ArgumentList?.Arguments.FirstOrDefault()?.Expression is TypeOfExpressionSyntax typeOf)
            {
                return typeOf.Type.ToString();
            }
        }

        return null;
    }
}
