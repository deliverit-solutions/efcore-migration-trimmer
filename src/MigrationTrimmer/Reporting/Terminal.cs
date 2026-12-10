namespace MigrationTrimmer.Reporting;

/// <summary>
/// What the standard output can show. Interactive: a terminal that redraws a progress line in
/// place (ANSI escape sequences, Unicode symbols). Otherwise (redirected to a file or a pipe, a
/// CI log, tests) every line is written once, in plain ASCII.
/// </summary>
internal sealed record Terminal(bool Interactive, bool Color, int Width)
{
    public static Terminal Plain { get; } = new(false, false, 0);

    /// <summary>
    /// The console's capabilities. CI services set CI=true and keep logs, where a redrawn line
    /// would leave a trace of every frame. On Windows the escape sequences are used only in
    /// Windows Terminal (WT_SESSION), which turns them on for every program; the classic console
    /// shows them as text unless the program enables them first. NO_COLOR (no-color.org) turns
    /// colors off and keeps the progress line.
    /// </summary>
    public static Terminal Detect()
    {
        if (Console.IsOutputRedirected
            || Environment.GetEnvironmentVariable("TERM") is "dumb"
            || IsSet("CI")
            || (OperatingSystem.IsWindows() && !IsSet("WT_SESSION")))
        {
            return Plain;
        }

        int width;
        try
        {
            width = Console.WindowWidth;
        }
        catch (IOException)
        {
            width = 0;
        }

        return new Terminal(true, !IsSet("NO_COLOR"), width > 0 ? width : 80);
    }

    private static bool IsSet(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 };
}
