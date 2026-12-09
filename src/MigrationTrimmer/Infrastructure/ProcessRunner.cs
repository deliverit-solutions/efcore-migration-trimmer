using System.Diagnostics;
using System.Text;

namespace MigrationTrimmer.Infrastructure;

internal sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError)
{
    public bool Succeeded => ExitCode == 0;

    public string CombinedOutput => StandardOutput + StandardError;
}

/// <summary>
/// Starts external processes (git, dotnet) without a shell: arguments are passed as a list,
/// so nothing is ever interpreted by a command interpreter.
/// </summary>
internal static class ProcessRunner
{
    private static readonly IReadOnlyDictionary<string, string> QuietDotnetEnvironment = new Dictionary<string, string>
    {
        ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
        ["DOTNET_NOLOGO"] = "1",
        ["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] = "1",
        ["MSBUILDTERMINALLOGGER"] = "off",
        // One-off builds in a temporary worktree: no long-lived MSBuild server holding files there.
        ["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0",
    };

    public static async Task<ProcessResult> RunAsync(
        string fileName,
        IEnumerable<string> arguments,
        string workingDirectory,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<string, string>? environment = null)
    {
        var (exitCode, output, error) = await RunCoreAsync(
                fileName, arguments, workingDirectory, environment, p => p.StandardOutput.ReadToEndAsync(CancellationToken.None), cancellationToken)
            .ConfigureAwait(false);
        return new ProcessResult(exitCode, output, error);
    }

    /// <summary>Like <see cref="RunAsync"/>, but returns standard output as raw bytes (file contents from git).</summary>
    public static async Task<(int ExitCode, byte[] StandardOutput, string StandardError)> RunBytesAsync(
        string fileName,
        IEnumerable<string> arguments,
        string workingDirectory,
        CancellationToken cancellationToken)
    {
        return await RunCoreAsync(fileName, arguments, workingDirectory, null, ReadBytesAsync, cancellationToken).ConfigureAwait(false);

        static async Task<byte[]> ReadBytesAsync(Process process)
        {
            using var buffer = new MemoryStream();
            await process.StandardOutput.BaseStream.CopyToAsync(buffer, CancellationToken.None).ConfigureAwait(false);
            return buffer.ToArray();
        }
    }

    private static async Task<(int ExitCode, T StandardOutput, string StandardError)> RunCoreAsync<T>(
        string fileName,
        IEnumerable<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string>? environment,
        Func<Process, Task<T>> readOutput,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        foreach (var (key, value) in QuietDotnetEnvironment)
        {
            startInfo.Environment[key] = value;
        }

        if (environment is not null)
        {
            foreach (var (key, value) in environment)
            {
                startInfo.Environment[key] = value;
            }
        }

        using var process = new Process { StartInfo = startInfo };
        try
        {
            process.Start();
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw TrimmerException.Precondition($"Could not start '{fileName}': {ex.Message}");
        }

        var stdout = readOutput(process);
        var stderr = process.StandardError.ReadToEndAsync(CancellationToken.None);

        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            throw;
        }

        return (process.ExitCode, await stdout.ConfigureAwait(false), await stderr.ConfigureAwait(false));
    }

    private static void TryKill(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // Already exited.
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Could not be killed; nothing more to do.
        }
    }
}
