using System.Runtime.InteropServices;
using MigrationTrimmer;
using MigrationTrimmer.Reporting;

using var cancellation = new CancellationTokenSource();

// First Ctrl+C (or SIGTERM from a CI runner): stop gracefully so the temporary worktree is
// removed. A second Ctrl+C terminates immediately.
Console.CancelKeyPress += (_, e) =>
{
    if (cancellation.IsCancellationRequested)
    {
        return;
    }

    e.Cancel = true;
    cancellation.Cancel();
};

using var sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
{
    context.Cancel = true;
    cancellation.Cancel();
});

var terminal = Terminal.Detect();
if (terminal.Interactive)
{
    Console.OutputEncoding = System.Text.Encoding.UTF8; // spinner and symbols
}

return await TrimmerApp.RunAsync(args, Console.Out, Console.Error, cancellation.Token, terminal).ConfigureAwait(false);
