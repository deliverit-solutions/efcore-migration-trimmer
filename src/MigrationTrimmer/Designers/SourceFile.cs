using System.Text;

namespace MigrationTrimmer.Designers;

/// <summary>
/// A C# source file, remembering how it was encoded so it can be written back byte for byte
/// except for the intended change. Files are read as UTF-8 (with or without a byte-order mark).
/// A file that is not valid UTF-8 (written in a legacy code page, which the compiler also
/// accepts) is read as Latin-1: every byte maps to one character and back, so the bytes the tool
/// does not change stay the same.
/// </summary>
internal sealed record SourceFile(string Text, bool HasBom, bool IsLatin1 = false)
{
    private static readonly byte[] Utf8Bom = [0xEF, 0xBB, 0xBF];

    public static SourceFile FromBytes(byte[] bytes)
    {
        var hasBom = bytes.AsSpan().StartsWith(Utf8Bom);
        try
        {
            var text = new UTF8Encoding(false, throwOnInvalidBytes: true)
                .GetString(hasBom ? bytes.AsSpan(Utf8Bom.Length) : bytes);
            return new SourceFile(text, hasBom);
        }
        catch (DecoderFallbackException)
        {
            return new SourceFile(Encoding.Latin1.GetString(bytes), HasBom: false, IsLatin1: true);
        }
    }

    public static SourceFile Read(string path) => FromBytes(File.ReadAllBytes(path));

    public byte[] ToBytes()
    {
        if (IsLatin1)
        {
            return Encoding.Latin1.GetBytes(Text);
        }

        var body = new UTF8Encoding(false).GetBytes(Text);
        return HasBom ? [.. Utf8Bom, .. body] : body;
    }

    public void Write(string path) => File.WriteAllBytes(path, ToBytes());

    public SourceFile WithText(string text) => this with { Text = text };
}
