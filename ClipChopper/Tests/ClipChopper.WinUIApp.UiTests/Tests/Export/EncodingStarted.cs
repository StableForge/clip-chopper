using ClipChopper.Editing;

namespace ClipChopper.WinUIApp.UiTests.Tests.Export;

internal sealed class EncodingStarted : IProgress<ExportProgress>
{
    private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task Started => _started.Task;

    public void Report(ExportProgress value)
    {
        if (value is { Stage: ExportStage.Encoding, Percent: null })
        {
            _started.TrySetResult();
        }
    }
}
