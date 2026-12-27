using System.Diagnostics.Tracing;
using ClipChopper.WinUIApp.UiTests.Driver;
using Microsoft.Diagnostics.NETCore.Client;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Parsers;

namespace ClipChopper.WinUIApp.UiTests.Infrastructure;

internal static class EditorHeap
{
    public static int Count(int processId, string type)
    {
        var provider = new EventPipeProvider(
            "Microsoft-Windows-DotNETRuntime",
            EventLevel.Informational,
            (long)ClrTraceEventParser.Keywords.GCHeapSnapshot
        );
        var client = new DiagnosticsClient(processId);
        using var session = client.StartEventPipeSession(provider, requestRundown: false);
        using var source = new EventPipeEventSource(session.EventStream);
        var counts = new Dictionary<ulong, int>();
        var names = new Dictionary<string, ulong>();
        source.Clr.TypeBulkType += types =>
        {
            for (var index = 0; index < types.Count; index++)
            {
                var entry = types.Values(index);
                names[entry.TypeName] = entry.TypeID;
            }
        };
        source.Clr.GCBulkNode += nodes =>
        {
            for (var index = 0; index < nodes.Count; index++)
            {
                var id = nodes.Values(index).TypeID;
                counts[id] = counts.GetValueOrDefault(id) + 1;
            }
        };
        using var complete = new ManualResetEventSlim();
        source.Clr.GCStop += gc =>
        {
            if (gc.Depth == GC.MaxGeneration && counts.Count > 0)
            {
                complete.Set();
            }
        };

        // Stop the session outside the reader so it can drain the last events.
        var reader = Task.Run(source.Process);
        var finished = complete.Wait(UiTiming.Timeout);
        session.Stop();
        reader.GetAwaiter().GetResult();
        if (!finished || source.EventsLost != 0 || Instances("ClipChopper.WinUIApp.Editor.MainWindow") != 1)
        {
            throw new InvalidOperationException("The editor heap snapshot is incomplete.");
        }
        var count = Instances(type);
        RunSafety.Record($"Live {type} instances: {count}.");
        return count;

        int Instances(string name) => names.TryGetValue(name, out var id) ? counts.GetValueOrDefault(id) : 0;
    }
}
