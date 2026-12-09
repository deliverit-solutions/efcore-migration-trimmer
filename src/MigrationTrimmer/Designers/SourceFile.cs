using System.Text;

namespace MigrationTrimmer.Designers;

/// <summary>
/// A C# source file read as UTF-8, remembering whether it had a byte-order mark so it can be
/// written back byte-for-byte except for the intended change.
/// </summary>
internal sealed record SourceFile(string Text, bool HasBom)
{
    private static readonly byte[] Utf8Bom = [0xEF, 0xBB, 0xBF];

    public static SourceFile FromBytes(byte[] bytes)
    {
        var hasBom = bytes.AsSpan().StartsWith(Utf8Bom);
        var text = new UTF8Encoding(false, throwOnInvalidBytes: true)
            .GetString(hasBom ? bytes.AsSpan(Utf8Bom.Length) : bytes);
        return new SourceFile(text, hasBom);
    }

    public static SourceFile Read(string path) => FromBytes(File.ReadAllBytes(path));

    public byte[] ToBytes()
    {
        var body = new UTF8Encoding(false).GetBytes(Text);
        return HasBom ? [.. Utf8Bom, .. body] : body;
    }

    public void Write(string path) => File.WriteAllBytes(path, ToBytes());

    public SourceFile WithText(string text) => this with { Text = text };
}
