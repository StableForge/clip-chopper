namespace ClipChopper.WinUIApp.UiTests.Infrastructure;

internal sealed class HistoryRetryContext(string destination, Action releaseWriter) : SynchronizationContext
{
    private int _released;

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
        // Publication and the first open run together. The retry posts after the trim exists.
        if (File.Exists(destination) && Interlocked.Exchange(ref _released, 1) == 0)
        {
            releaseWriter();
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
