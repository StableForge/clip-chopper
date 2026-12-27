using System.Diagnostics;

namespace ClipChopper.WinUIApp.UiTests.Infrastructure;

internal sealed class HistoryRetryContext(string destination, Action releaseWriter, int releaseOnRetry = 1) : SynchronizationContext
{
    private int _retries;
    private readonly Stopwatch _wait = new();

    public TimeSpan TimeSinceFirstRetry => _wait.Elapsed;

    public T Run<T>(Func<T> action)
    {
        var previous = Current;
        try
        {
            SetSynchronizationContext(this);
            return action();
        }
        finally
        {
            SetSynchronizationContext(previous);
        }
    }

    public override void Post(SendOrPostCallback callback, object? state)
    {
        // Publication and the first open run together. Each retry posts after the trim exists.
        if (File.Exists(destination))
        {
            var retry = Interlocked.Increment(ref _retries);
            if (retry == 1)
            {
                _wait.Start();
            }
            if (retry == releaseOnRetry)
            {
                _wait.Stop();
                releaseWriter();
            }
        }

        base.Post(
            _ => Run(() =>
            {
                callback(state);
                return true;
            }),
            null
        );
    }
}
