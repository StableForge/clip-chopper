using ClipChopper.WinUIApp.UiTests.Driver;
using ClipChopper.WinUIApp.UiTests.Infrastructure;
using ClipChopper.WinUIApp.UiTests.Platform;
using FlaUI.Core.Tools;
using Xunit;

namespace ClipChopper.WinUIApp.UiTests.Tests.Settings;

[Collection("UI")]
public sealed class SecondaryWindowTests
{
    private const int Openings = 5;
    private readonly TestClipFixture _clip;

    public SecondaryWindowTests(TestClipFixture clip)
    {
        _clip = clip;
    }

    [UiTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ClosedWindowsReleaseTheirDrawingObjects(bool advancedSave)
    {
        // Allow one window to finish closing. The leak kept about 40 objects per window.
        const int allowedGrowth = 60;
        using var folder = new TestSettingsFolder();
        using var app = _clip.OpenInAppWithSettings(folder.Path);
        Close(Open(app, advancedSave));
        var before = DrawingObjects.Count(app.ProcessId);

        for (var opening = 0; opening < Openings; opening++)
        {
            Close(Open(app, advancedSave));
        }

        long growth = 0;
        var released = Retry.WhileFalse(
            () =>
            {
                growth = DrawingObjects.Count(app.ProcessId) - before;
                return growth < allowedGrowth;
            },
            UiTiming.Timeout,
            UiTiming.PollInterval,
            throwOnTimeout: false
        );
        var name = advancedSave ? "Advanced Save" : "Settings";
        RunSafety.Record($"GDI object count changed by {growth} after closing {name} {Openings} times.");
        Assert.True(released.Result, $"The editor kept {growth} drawing objects after {Openings} closed windows.");
    }

    [UiTheory]
    [InlineData(false, "ClipChopper.WinUIApp.Settings.SettingsWindow")]
    [InlineData(true, "ClipChopper.WinUIApp.AdvancedSave.AdvancedSaveWindow")]
    public void ClosedWindowsLeaveTheManagedHeap(bool advancedSave, string type)
    {
        using var folder = new TestSettingsFolder();
        using var app = _clip.OpenInAppWithSettings(folder.Path);
        var window = Open(app, advancedSave);
        Assert.Equal(1, EditorHeap.Count(app.ProcessId, type));
        Close(window);

        var released = Retry.WhileFalse(
            () => EditorHeap.Count(app.ProcessId, type) == 0,
            UiTiming.Timeout,
            UiTiming.PollInterval,
            throwOnTimeout: false
        );
        Assert.True(released.Result, $"The editor kept a closed {type} alive.");
    }

    private static IntPtr Open(ClipChopperApp app, bool advancedSave)
    {
        return advancedSave ? app.OpenAdvancedSave().Handle : app.OpenSettings().Handle;
    }

    private static void Close(IntPtr window)
    {
        DesktopWindows.Close(window);
        var closed = Retry.WhileTrue(
            () => OwnedDialogFinder.IsOpen(window),
            UiTiming.Timeout,
            UiTiming.PollInterval,
            throwOnTimeout: false
        );
        Assert.True(closed.Success, "The window stays open.");
    }
}
