using System.Runtime.InteropServices;
using MigrationTrimmer;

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

return await TrimmerApp.RunAsync(args, Console.Out, Console.Error, cancellation.Token).ConfigureAwait(false);
