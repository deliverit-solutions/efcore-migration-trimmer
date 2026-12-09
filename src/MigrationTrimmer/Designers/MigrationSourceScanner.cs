using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using MigrationTrimmer.Infrastructure;

namespace MigrationTrimmer.Designers;

/// <summary>A file that holds <c>BuildTargetModel</c> for one migration.</summary>
internal sealed record DesignerFileInfo(string Path, string MigrationId, string? ContextName, string ClassFullName);

/// <summary>An Up/Down body that reads something outside the model (environment, configuration...).</summary>
internal sealed record EnvironmentDependency(string ClassFullName, string Reason);

/// <summary>What <see cref="MigrationSourceScanner.Scan"/> found in a project's sources.</summary>
internal sealed record SourceScan(IReadOnlyList<DesignerFileInfo> Designers, IReadOnlyList<EnvironmentDependency> Dependencies)
{
    /// <summary>The Designer files of one context and of the given migrations.</summary>
    public List<DesignerFileInfo> DesignersOf(string contextType, IEnumerable<string> ids)
    {
        var wanted = ids.ToHashSet(StringComparer.Ordinal);
        return Designers
            .Where(d => d.ContextName is null || MigrationSourceScanner.ContextMatches(d.ContextName, contextType))
            .Where(d => wanted.Contains(d.MigrationId))
            .ToList();
    }

    /// <summary>
    /// Migrations among <paramref name="designers"/> whose Up/Down reads the environment, with the
    /// first reason found, in source order.
    /// </summary>
    public Dictionary<string, string> EnvironmentDependentIds(IEnumerable<DesignerFileInfo> designers)
    {
        var idOfClass = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var designer in designers)
        {
            idOfClass.TryAdd(designer.ClassFullName, designer.MigrationId);
        }

        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var dependency in Dependencies)
        {
            if (idOfClass.TryGetValue(dependency.ClassFullName, out var id))
            {
                result.TryAdd(id, dependency.Reason);
            }
        }

        return result;
    }
}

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

    public static SourceScan Scan(string projectDirectory)
    {
        // Files are parsed in parallel; the results keep the order of the files.
        var files = Concurrent.Map(EnumerateSourceFiles(projectDirectory).ToList(), ScanFile);
        return new SourceScan(files.SelectMany(f => f.Designers).ToList(), files.SelectMany(f => f.Dependencies).ToList());
    }

    private static (List<DesignerFileInfo> Designers, List<EnvironmentDependency> Dependencies) ScanFile(string file)
    {
        var designers = new List<DesignerFileInfo>();
        var dependencies = new List<EnvironmentDependency>();
        {
            var text = SourceFile.Read(file).Text;
            var root = CSharpSyntaxTree.ParseText(text, path: file).GetCompilationUnitRoot();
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

    /// <summary>True when a <c>[DbContext(typeof(X))]</c> type name names the context type.</summary>
    internal static bool ContextMatches(string attributeTypeName, string contextFullName)
    {
        var name = attributeTypeName.Replace("global::", string.Empty, StringComparison.Ordinal);
        return string.Equals(name, contextFullName, StringComparison.Ordinal)
               || contextFullName.EndsWith("." + name, StringComparison.Ordinal);
    }

    internal static string? FindEnvironmentDependency(SyntaxNode body)
    {
        foreach (var node in body.DescendantNodes())
        {
            switch (node)
            {
                case MemberAccessExpressionSyntax access
                    when ReceiverName(access.Expression) is { } receiver
                         && EnvironmentMembers.TryGetValue($"{receiver}.{access.Name.Identifier.ValueText}", out var reason):
                    return reason;
                case IdentifierNameSyntax identifier
                    when EnvironmentIdentifiers.TryGetValue(identifier.Identifier.ValueText, out var reason)
                         && IsReference(identifier):
                    return reason;
            }
        }

        return null;
    }

    /// <summary>The type name a member is read from: <c>DateTime</c> in <c>DateTime.Now</c>,
    /// <c>System.DateTime.Now</c> and <c>global::System.DateTime.Now</c>.</summary>
    private static string? ReceiverName(ExpressionSyntax expression) =>
        expression switch
        {
            IdentifierNameSyntax name => name.Identifier.ValueText,
            MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText,
            AliasQualifiedNameSyntax alias => alias.Name.Identifier.ValueText,
            _ => null,
        };

    /// <summary>
    /// False where the identifier only names something: an anonymous-type member or named
    /// argument (<c>File = table.Column...</c>, <c>File: ...</c>), an object-initializer target,
    /// or the member in <c>x.File</c>. A qualified type that is itself read from
    /// (<c>System.IO.File.ReadAllText</c>) is a reference; <c>ActiveProvider</c> is always read as
    /// a member (<c>migrationBuilder.ActiveProvider</c>).
    /// </summary>
    private static bool IsReference(IdentifierNameSyntax identifier) =>
        identifier.Parent switch
        {
            NameEqualsSyntax or NameColonSyntax => false,
            MemberAccessExpressionSyntax access when access.Name == identifier =>
                identifier.Identifier.ValueText == "ActiveProvider"
                || access.Parent is MemberAccessExpressionSyntax outer && outer.Expression == access,
            AssignmentExpressionSyntax { Parent: InitializerExpressionSyntax } assignment when assignment.Left == identifier => false,
            _ => true,
        };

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
