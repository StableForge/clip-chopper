using ClipChopper.Editing;

namespace ClipChopper.WinUIApp.UiTests.Infrastructure;

internal sealed class ChangeRecordingOnExport(Action change) : IProgress<ExportProgress>
{
    public ExportStage? ChangedAt { get; private set; }

    public void Report(ExportProgress value)
    {
        if (value.Percent == null && ChangedAt == null)
        {
            change();
            ChangedAt = value.Stage;
        }
    }
}
