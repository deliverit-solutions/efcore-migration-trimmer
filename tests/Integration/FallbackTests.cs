using System.Text.RegularExpressions;
using MigrationTrimmer.Commands;

namespace MigrationTrimmer.IntegrationTests;

/// <summary>
/// A deep proposal whose SQL differs (or throws) must fall back to whole entities, and never
/// reach the user's tree. No fixture makes a correct deep proposal change the SQL, so the test
/// breaks every proposal: it removes the <c>HasKey</c> statements. (Changing a length would not
/// do: operations carry their own column types, so most migrations do not read it.)
/// </summary>
public sealed partial class FallbackTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Deep_proposals_that_change_the_sql_fall_back_to_whole_entities()
    {
        var provider = Provider.SqlServer;
        await using var repository = await FixtureRepository.CreateAsync(Token);
        var original = repository.DesignerFiles(provider).ToDictionary(f => f, File.ReadAllText);

        TrimCommand.DeepResultForTests = result => result with { Text = HasKey().Replace(result.Text, "") };
        ToolResult trim;
        try
        {
            trim = await repository.TrimAsync(provider, Token);
        }
        finally
        {
            TrimCommand.DeepResultForTests = null;
        }

        Assert.True(trim.ExitCode == ExitCodes.Success, trim.ToString());
        TestContext.Current.SendDiagnosticMessage(trim.Output);
        Assert.True(trim.Output.Contains("less deeply", StringComparison.Ordinal), trim.ToString());
        Assert.True(trim.Output.Contains("(partial: keeps", StringComparison.Ordinal), trim.ToString());

        // A broken proposal may still be written when its SQL did not change; what must hold is
        // the SQL, which verify compares again.
        Assert.Contains(original, kv => File.ReadAllText(kv.Key) != kv.Value);
        var verify = await repository.VerifyAsync(provider, Token);
        Assert.True(verify.ExitCode == ExitCodes.Success, verify.ToString());
    }

    [GeneratedRegex(@"\n[ \t]*b\.HasKey\([^;]*;")]
    private static partial Regex HasKey();
}
