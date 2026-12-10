using System.Diagnostics;
using System.Globalization;

namespace MigrationTrimmer.Reporting;

/// <summary>
/// Writes what a command does: steps with their duration, details with --verbose, and plain
/// lines. In an interactive terminal the running step is one line redrawn in place, with a
/// spinner, its status, a progress bar and the time so far; elsewhere each step writes a line
/// when it starts and one when it ends, so logs stay readable.
/// </summary>
internal sealed class Reporter : IDisposable
{
    private static readonly string[] Frames = ["⠋", "⠙", "⠹", "⠸", "⠼", "⠴", "⠦", "⠧", "⠇", "⠏"];
    private const int BarWidth = 20;

    private readonly TextWriter _output;
    private readonly Lock _lock = new();
    private readonly Timer? _timer;
    private Step? _current;
    private int _frame;
    private bool _drawn; // the progress line is on screen and must be cleared before other output

    public Reporter(TextWriter output, Terminal terminal, bool verbose)
    {
        _output = output;
        Terminal = terminal;
        Verbose = verbose;
        if (terminal.Interactive)
        {
            _timer = new Timer(_ => Tick(), null, Timeout.Infinite, Timeout.Infinite);
        }
    }

    public Terminal Terminal { get; }

    public bool Verbose { get; }

    /// <summary>A line that is always written.</summary>
    public void Line(string text = "")
    {
        lock (_lock)
        {
            Clear();
            _output.WriteLine(text);
            Draw();
        }
    }

    /// <summary>A line written only with --verbose, indented under the step that runs.</summary>
    public void Detail(string text)
    {
        if (Verbose)
        {
            Line("  " + Dim(text));
        }
    }

    public Step Start(string title)
    {
        lock (_lock)
        {
            if (_current is { } previous)
            {
                Finish(previous, result: null, failed: false);
            }

            var step = new Step(this, title);
            _current = step;
            if (Terminal.Interactive)
            {
                Draw();
                _timer!.Change(100, 100);
            }
            else
            {
                _output.WriteLine(title + "...");
            }

            return step;
        }
    }

    /// <summary>Ends the step that is still running as failed: an error follows on stderr.</summary>
    public void Dispose()
    {
        lock (_lock)
        {
            if (_current is { } step)
            {
                Finish(step, result: null, failed: true);
            }
        }

        _timer?.Dispose();
    }

    public string Green(string text) => Style("32", text);

    public string Yellow(string text) => Style("33", text);

    public string Red(string text) => Style("31", text);

    public string Bold(string text) => Style("1", text);

    public string Dim(string text) => Style("2", text);

    private string Cyan(string text) => Style("36", text);

    private string Style(string code, string text) => Terminal.Color && text.Length > 0 ? $"\e[{code}m{text}\e[0m" : text;

    internal void Complete(Step step, string? result)
    {
        lock (_lock)
        {
            if (ReferenceEquals(_current, step))
            {
                Finish(step, result, failed: false);
            }
        }
    }

    // Called with the lock held.
    private void Finish(Step step, string? result, bool failed)
    {
        _current = null;
        _timer?.Change(Timeout.Infinite, Timeout.Infinite);
        var elapsed = Duration(step.Elapsed);
        if (Terminal.Interactive)
        {
            Clear();
            var mark = failed ? Red("✗") : Green("✓");
            var text = result is null ? step.Title : $"{step.Title} · {result}";
            _output.WriteLine($"{mark} {text}  {Dim(elapsed)}");
        }
        else if (!failed)
        {
            _output.WriteLine($"  {result ?? "done"} ({elapsed})");
        }
    }

    private void Tick()
    {
        lock (_lock)
        {
            _frame = (_frame + 1) % Frames.Length;
            Draw();
        }
    }

    // Called with the lock held.
    private void Draw()
    {
        if (!Terminal.Interactive || _current is not { } step)
        {
            return;
        }

        // The line must fit: a wrapped line cannot be redrawn in place. Drop the bar first, then
        // shorten the text.
        var elapsed = Duration(step.Elapsed);
        var text = step.Status is { } status ? $"{step.Title} · {status}" : step.Title;
        var count = step.Progress is { Total: > 0 } progress
            ? string.Create(CultureInfo.InvariantCulture, $"{Math.Min(progress.Done, progress.Total)}/{progress.Total}")
            : null;
        var available = Terminal.Width - 1 - 2 - 2 - elapsed.Length; // spinner and spaces, elapsed
        var bar = "";
        var barLength = 0; // on screen, without escape sequences
        if (count is not null && text.Length + 3 + BarWidth + count.Length <= available)
        {
            bar = "  " + Bar(step.Progress!.Done, step.Progress.Total) + " " + count;
            barLength = 3 + BarWidth + count.Length;
        }
        else if (count is not null)
        {
            bar = "  " + count;
            barLength = 2 + count.Length;
        }

        if (text.Length + barLength > available)
        {
            text = available - barLength > 1 ? text[..(available - barLength - 1)] + "…" : "";
        }

        _output.Write($"\r{Cyan(Frames[_frame])} {text}{bar}  {Dim(elapsed)}\e[K");
        _output.Flush();
        _drawn = true;
    }

    // Called with the lock held.
    private void Clear()
    {
        if (_drawn)
        {
            _output.Write("\r\e[K");
            _drawn = false;
        }
    }

    private string Bar(int done, int total)
    {
        var filled = (int)Math.Round(BarWidth * Math.Clamp((double)done / total, 0, 1));
        return Cyan(new string('━', filled)) + Dim(new string('─', BarWidth - filled));
    }

    /// <summary>A duration as people read it: 3.2s, 38s, 4m 12s, 1h 05m.</summary>
    internal static string Duration(TimeSpan time) => time.TotalSeconds switch
    {
        < 10 => string.Create(CultureInfo.InvariantCulture, $"{Math.Floor(time.TotalSeconds * 10) / 10:0.0}s"),
        < 60 => string.Create(CultureInfo.InvariantCulture, $"{(int)time.TotalSeconds}s"),
        < 3600 => string.Create(CultureInfo.InvariantCulture, $"{(int)time.TotalMinutes}m {time.Seconds}s"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{(int)time.TotalHours}h {time.Minutes:00}m"),
    };
}

/// <summary>One step of a command. Its status and progress are shown in an interactive terminal.</summary>
internal sealed class Step
{
    private readonly Reporter _reporter;
    private readonly Stopwatch _timer = Stopwatch.StartNew();
    private volatile StepProgress? _progress;
    private volatile string? _status;

    internal Step(Reporter reporter, string title)
    {
        _reporter = reporter;
        Title = title;
    }

    public string Title { get; }

    public string? Status => _status;

    public StepProgress? Progress => _progress;

    public TimeSpan Elapsed => _timer.Elapsed;

    /// <summary>What the step does now, e.g. "pass 2: build"; clears the progress.</summary>
    public void SetStatus(string? status)
    {
        _status = status;
        _progress = null;
    }

    public void Report(int done, int total) => _progress = new StepProgress(done, total);

    /// <summary>
    /// Progress of run <paramref name="run"/> (from 0) of <paramref name="runs"/> runs over the
    /// same items, shown as one bar.
    /// </summary>
    public IProgress<(int Done, int Total)> Runs(int run, int runs) => new RunProgress(this, run, runs);

    public void Detail(string text) => _reporter.Detail(text);

    public void Complete(string? result = null) => _reporter.Complete(this, result);

    private sealed class RunProgress(Step step, int run, int runs) : IProgress<(int Done, int Total)>
    {
        public void Report((int Done, int Total) value) => step.Report((run * value.Total) + value.Done, runs * value.Total);
    }
}

internal sealed record StepProgress(int Done, int Total);
