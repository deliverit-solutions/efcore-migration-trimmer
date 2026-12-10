using System.Text.RegularExpressions;

namespace MigrationTrimmer.Tests;

/// <summary>
/// Rewrites Designer code written by EF Core 11 into the shapes older `dotnet ef` versions wrote,
/// so tests can run the trimmers on histories that span EF Core versions. Each shape is taken
/// from the snapshot generator tests of `dotnet/efcore`
/// (test/EFCore.Design.Tests/Migrations/ModelSnapshotSqlServerTest.cs at the tag named):
/// <list type="bullet">
/// <item><see cref="Ef6To10"/>: v6.0.0 to v8.0.0 tests show
/// <c>SqlServerPropertyBuilderExtensions.UseIdentityColumn(b.Property&lt;int&gt;("Id"));</c> as a
/// statement of its own; v9.0.0 and v10.0.0 write the same from
/// CSharpSnapshotGenerator.GenerateAnnotations (type-qualified calls on the builder expression).
/// EF Core 11 introduced <c>var id = b.Property...</c> (CSharpSnapshotGenerator.AppendChainedBuilderHeader).</item>
/// <item><see cref="Ef5"/>: v5.0.0 tests show <c>.UseIdentityColumn()</c> chained on the property
/// and <c>.UseIdentityColumns()</c> on the model builder.</item>
/// <item><see cref="Ef3"/>: v3.1.0 tests show
/// <c>.HasAnnotation("SqlServer:ValueGenerationStrategy", SqlServerValueGenerationStrategy.IdentityColumn)</c>
/// chained on the property and on the model builder.</item>
/// </list>
/// </summary>
internal static partial class DesignerFormats
{
    /// <summary>
    /// <c>var x = b.Property(...)...; Ext.M(x, ...);</c> becomes
    /// <c>b.Property(...)...; Ext.M(b.Property(...), ...);</c>.
    /// </summary>
    public static string Ef6To10(string ef11)
    {
        var text = ef11;
        while (Declaration().Match(text) is { Success: true } declaration)
        {
            var name = declaration.Groups["name"].Value;
            var receiver = declaration.Groups["receiver"].Value;
            var rest = text[(declaration.Index + declaration.Length)..];
            var next = Declaration().Match(rest);
            var scope = next.Success ? rest[..next.Index] : rest;
            var replaced = Regex.Replace(scope, $@"(\w+Extensions\.\w+\(){Regex.Escape(name)}\b", m => m.Groups[1].Value + receiver);
            text = text[..declaration.Index] + declaration.Groups["indent"].Value + receiver + replaced + (next.Success ? rest[next.Index..] : "");
        }

        return text;
    }

    /// <summary>EF Core 5: identity as chained calls.</summary>
    public static string Ef5(string ef11) =>
        Chain(ef11, ".UseIdentityColumn()", ".UseIdentityColumns()");

    /// <summary>EF Core 3.1: identity as annotations.</summary>
    public static string Ef3(string ef11) =>
        Chain(
            ef11,
            ".HasAnnotation(\"SqlServer:ValueGenerationStrategy\", SqlServerValueGenerationStrategy.IdentityColumn)",
            ".HasAnnotation(\"SqlServer:ValueGenerationStrategy\", SqlServerValueGenerationStrategy.IdentityColumn)");

    private static string Chain(string ef11, string propertyCall, string modelCall)
    {
        var text = Ef6To10(ef11);
        text = IdentityStatement().Replace(text, m => m.Groups["statement"].Value.TrimEnd(';') + "\n" + m.Groups["indent"].Value + "    " + propertyCall + ";");
        return ModelIdentity().Replace(text, m => m.Groups["chain"].Value + "\n" + m.Groups["indent"].Value + "    " + modelCall + ";");
    }

    [GeneratedRegex(@"(?<indent>^[ \t]*)var (?<name>\w+) = (?<receiver>b\d*\.(?:Property<[^>]+>|HasKey|HasIndex)\((?:[^()""]|""[^""]*"")*\))", RegexOptions.Multiline)]
    private static partial Regex Declaration();

    // A property statement followed by a blank line and its identity call.
    [GeneratedRegex(@"(?<statement>(?<indent>^[ \t]*)b\d*\.Property<[^\n]*(?:\n[ \t]+\.[^\n]*)*;)\n[ \t]*\n[ \t]*\w+PropertyBuilderExtensions\.UseIdentity\w*Column\([^;]*\);", RegexOptions.Multiline)]
    private static partial Regex IdentityStatement();

    // modelBuilder.HasDefaultSchema(...)...; then a blank line and the model-level identity call.
    [GeneratedRegex(@"(?<chain>(?<indent>^[ \t]*)modelBuilder\n(?:[ \t]+\.[^\n]*\n)*[ \t]+\.[^\n]*);\n[ \t]*\n[ \t]*\w+ModelBuilderExtensions\.UseIdentity\w*Columns\(modelBuilder\);", RegexOptions.Multiline)]
    private static partial Regex ModelIdentity();
}
