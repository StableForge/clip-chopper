using System;
using System.Threading;
using ClipChopper.Logging;
using Microsoft.UI.Dispatching;

namespace ClipChopper.WinUIApp.Startup;

internal sealed class CrashLoggingContext : DispatcherQueueSynchronizationContext
{
    private readonly DispatcherQueue _queue;
    private readonly CrashLog _log;

    public CrashLoggingContext(DispatcherQueue queue, CrashLog log)
        : base(queue)
    {
        _queue = queue;
        _log = log;
    }

    public override void Post(SendOrPostCallback callback, object? state)
    {
        // The queue takes no more work after the last window closes. Nothing is left to update then.
        _queue.TryEnqueue(Invoke);

        void Invoke()
        {
            // Async event failures can leave the dispatcher without reaching either unhandled exception event.
            try
            {
                callback(state);
            }
            catch (Exception error)
            {
                _log.Write(error);
                throw;
            }
        }
    }
}
