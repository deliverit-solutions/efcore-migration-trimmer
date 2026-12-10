using System.Runtime.ExceptionServices;

namespace MigrationTrimmer.Infrastructure;

/// <summary>Runs independent work items (git reads, file parsing) on several threads.</summary>
internal static class Concurrent
{
    /// <summary>The synchronous form of <see cref="MapAsync"/>, for CPU work such as parsing.</summary>
    public static TResult[] Map<TItem, TResult>(IReadOnlyList<TItem> items, Func<TItem, TResult> map)
    {
        var results = new TResult[items.Count];
        var errors = new ExceptionDispatchInfo?[items.Count];
        Parallel.For(0, items.Count, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, index =>
        {
            try
            {
                results[index] = map(items[index]);
            }
            catch (Exception ex)
            {
                errors[index] = ExceptionDispatchInfo.Capture(ex);
            }
        });

        ThrowFirst(errors);
        return results;
    }

    /// <summary>
    /// Maps every item, at most <see cref="Environment.ProcessorCount"/> at a time, and returns the
    /// results in input order. When items fail, the exception of the first failing item in input
    /// order is thrown, so errors do not depend on timing.
    /// </summary>
    public static async Task<TResult[]> MapAsync<TItem, TResult>(
        IReadOnlyList<TItem> items,
        Func<TItem, CancellationToken, Task<TResult>> map,
        CancellationToken cancellationToken)
    {
        var results = new TResult[items.Count];
        var errors = new ExceptionDispatchInfo?[items.Count];
        var options = new ParallelOptions
        {
            MaxDegreeOfParallelism = Environment.ProcessorCount,
            CancellationToken = cancellationToken,
        };
        await Parallel.ForEachAsync(Enumerable.Range(0, items.Count), options, async (index, token) =>
            {
                try
                {
                    results[index] = await map(items[index], token).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    errors[index] = ExceptionDispatchInfo.Capture(ex);
                }
            })
            .ConfigureAwait(false);

        ThrowFirst(errors);
        return results;
    }

    private static void ThrowFirst(ExceptionDispatchInfo?[] errors)
    {
        foreach (var error in errors)
        {
            error?.Throw();
        }
    }
}
