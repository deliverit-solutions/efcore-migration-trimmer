using System.Text.RegularExpressions;
using MigrationTrimmer.Tests;

namespace MigrationTrimmer.IntegrationTests;

/// <summary>
/// Histories span EF Core versions. The fixture Designer files are rewritten into the shapes
/// older `dotnet ef` versions wrote (see <see cref="DesignerFormats"/>) and committed; trimming
/// must still keep the SQL identical and trim as deeply as on EF Core 11 files.
/// </summary>
public sealed class OlderDesignerFormatTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // EF Core 5 and 3.1 shapes are SQL Server identity calls and annotations.
    public static TheoryData<string, string> Cases => new()
    {
        { "SqlServer", "6-10" },
        { "SqlServer", "3.1" },
        { "Npgsql", "6-10" },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Files_written_by_older_ef_core_versions_trim_like_ef_core_11_files(string providerName, string format)
    {
        var provider = Provider.Get(providerName);
        await using var repository = await FixtureRepository.CreateAsync(Token);
        foreach (var file in repository.DesignerFiles(provider))
        {
            var text = await File.ReadAllTextAsync(file, Token);
            var converted = format switch
            {
                "6-10" => DesignerFormats.Ef6To10(text),
                "5" => DesignerFormats.Ef5(text),
                _ => DesignerFormats.Ef3(text),
            };
            Assert.DoesNotContain("var id = ", converted, StringComparison.Ordinal);
            await File.WriteAllTextAsync(file, converted, Token);
        }

        await repository.CommitAllAsync($"Designer files in the EF Core {format} shape", Token);

        var trim = await repository.TrimAsync(provider, Token);

        Assert.True(trim.ExitCode == ExitCodes.Success, trim.ToString());
        TestContext.Current.SendDiagnosticMessage($"{provider} {format}: {trim.Output}");
        Assert.True(Regex.IsMatch(trim.Output, @"keys only: (.*, )?Order(,|$)", RegexOptions.Multiline), trim.ToString());
        Assert.True(TrimReportLines.KeptCount(trim.Output) == 3, trim.ToString());
        Assert.False(trim.Output.Contains("less deeply", StringComparison.Ordinal), trim.ToString());

        var verify = await repository.VerifyAsync(provider, Token);
        Assert.True(verify.ExitCode == ExitCodes.Success, verify.ToString());
    }
}
