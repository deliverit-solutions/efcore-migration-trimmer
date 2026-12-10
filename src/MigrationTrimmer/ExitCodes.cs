namespace MigrationTrimmer;

/// <summary>Process exit codes. Public contract: see README.md.</summary>
internal static class ExitCodes
{
    public const int Success = 0;
    public const int SqlDiffers = 1;
    public const int UsageOrPrecondition = 2;
    public const int BuildError = 3;
}

/// <summary>An expected failure that ends the command with a message and an exit code.</summary>
internal sealed class TrimmerException(int exitCode, string message) : Exception(message)
{
    public int ExitCode { get; } = exitCode;

    public static TrimmerException Precondition(string message) => new(ExitCodes.UsageOrPrecondition, message);

    public static TrimmerException Build(string message) => new(ExitCodes.BuildError, message);
}
