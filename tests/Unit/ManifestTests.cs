using MigrationTrimmer.Manifest;

namespace MigrationTrimmer.UnitTests;

public sealed class ManifestTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "ef-trim-unit-" + Guid.NewGuid().ToString("N"));

    public ManifestTests() => Directory.CreateDirectory(_directory);

    private const string Commit = "0123456789abcdef0123456789abcdef01234567";
    private const string Sha = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void Serializes_sorted_with_one_entry_per_line()
    {
        var manifest = new TrimManifest(Path.Combine(_directory, TrimManifest.FileName));
        manifest.Set("20240201000000_B.Designer.cs", new ManifestEntry("bbb", "222"));
        manifest.Set("20240101000000_A.Designer.cs", new ManifestEntry("aaa", "111"));

        Assert.Equal(
            """
            {
              "version": 1,
              "files": {
                "20240101000000_A.Designer.cs": { "commit": "aaa", "sha256": "111" },
                "20240201000000_B.Designer.cs": { "commit": "bbb", "sha256": "222" }
              }
            }

            """.Replace("\r\n", "\n", StringComparison.Ordinal),
            manifest.Serialize());
    }

    [Fact]
    public void Round_trips_through_a_file()
    {
        var path = Path.Combine(_directory, TrimManifest.FileName);
        var manifest = new TrimManifest(path);
        manifest.Set("sub/20240101000000_A.Designer.cs", new ManifestEntry(Commit, Sha));
        manifest.Save();

        var loaded = TrimManifest.Load(path);

        Assert.Equal(new ManifestEntry(Commit, Sha), loaded.Files["sub/20240101000000_A.Designer.cs"]);
        Assert.Equal(Path.Combine(_directory, "sub", "20240101000000_A.Designer.cs"), loaded.AbsolutePathOf("sub/20240101000000_A.Designer.cs"));
    }

    [Fact]
    public void Saving_an_empty_manifest_deletes_the_file()
    {
        var path = Path.Combine(_directory, TrimManifest.FileName);
        var manifest = new TrimManifest(path);
        manifest.Set("A.Designer.cs", new ManifestEntry("aaa", "111"));
        manifest.Save();

        manifest.Remove("A.Designer.cs");
        manifest.Save();

        Assert.False(File.Exists(path));
    }

    [Fact]
    public void Rejects_a_newer_manifest_version()
    {
        var path = Path.Combine(_directory, TrimManifest.FileName);
        File.WriteAllText(path, """{ "version": 99, "files": {} }""");

        var error = Assert.Throws<TrimmerException>(() => TrimManifest.Load(path));

        Assert.Equal(ExitCodes.UsageOrPrecondition, error.ExitCode);
    }

    [Theory]
    [InlineData("""{ "version": 1.5, "files": {} }""")]
    [InlineData("""{ "version": 1e10, "files": {} }""")]
    [InlineData("""{ "version": 1, "files": [] }""")]
    [InlineData("""[ 1 ]""")]
    public void Rejects_malformed_manifests_with_a_precondition_error(string json)
    {
        var path = Path.Combine(_directory, TrimManifest.FileName);
        File.WriteAllText(path, json);

        var error = Assert.Throws<TrimmerException>(() => TrimManifest.Load(path));

        Assert.Equal(ExitCodes.UsageOrPrecondition, error.ExitCode);
    }

    [Theory]
    [InlineData("20240101000000_A.Designer.cs", true)]
    [InlineData("2024/20240101000000_A.Designer.cs", true)]
    [InlineData("../20240101000000_A.Designer.cs", false)]
    [InlineData("a/../../b.Designer.cs", false)]
    [InlineData("/etc/x.cs", false)]
    [InlineData("build/script.sh", false)]
    [InlineData("a//b.cs", false)]
    [InlineData("a\\b.cs", false)]
    public void Validates_keys(string key, bool expected) =>
        Assert.Equal(expected, TrimManifest.IsValidKey(key));

    [Fact]
    public void Rejects_a_key_outside_the_manifest_directory()
    {
        var path = Path.Combine(_directory, TrimManifest.FileName);
        File.WriteAllText(path, """{ "version": 1, "files": { "../x.cs": { "commit": "a", "sha256": "b" } } }""");

        Assert.Throws<TrimmerException>(() => TrimManifest.Load(path));
    }

    [Fact]
    public void Rejects_an_entry_without_commit()
    {
        var path = Path.Combine(_directory, TrimManifest.FileName);
        File.WriteAllText(path, """{ "version": 1, "files": { "x.cs": { "sha256": "b" } } }""");

        Assert.Throws<TrimmerException>(() => TrimManifest.Load(path));
    }

    [Theory]
    [InlineData("--output=x", Sha)]
    [InlineData("HEAD", Sha)]
    [InlineData("0123456789abcdef0123456789abcdef0123456", Sha)] // 39 digits
    [InlineData("0123456789abcdef0123456789abcdef0123456g", Sha)]
    [InlineData(Commit, "1234")]
    [InlineData(Commit, Commit)]
    public void Rejects_an_entry_whose_commit_or_sha256_is_not_a_full_hex_hash(string commit, string sha)
    {
        var path = Path.Combine(_directory, TrimManifest.FileName);
        File.WriteAllText(path, $$"""{ "version": 1, "files": { "x.cs": { "commit": "{{commit}}", "sha256": "{{sha}}" } } }""");

        var error = Assert.Throws<TrimmerException>(() => TrimManifest.Load(path));

        Assert.Equal(ExitCodes.UsageOrPrecondition, error.ExitCode);
    }

    [Fact]
    public void Accepts_sha1_and_sha256_commit_hashes()
    {
        var path = Path.Combine(_directory, TrimManifest.FileName);
        File.WriteAllText(path, $$"""{ "version": 1, "files": { "a.cs": { "commit": "{{Commit}}", "sha256": "{{Sha}}" }, "b.cs": { "commit": "{{Sha}}", "sha256": "{{Sha}}" } } }""");

        Assert.Equal(2, TrimManifest.Load(path).Files.Count);
    }

    [Fact]
    public void Rejects_invalid_json()
    {
        var path = Path.Combine(_directory, TrimManifest.FileName);
        File.WriteAllText(path, "{ not json");

        Assert.Throws<TrimmerException>(() => TrimManifest.Load(path));
    }
}
