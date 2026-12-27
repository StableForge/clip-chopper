using ClipChopper.WinUIApp.UiTests.Driver;
using ClipChopper.WinUIApp.UiTests.Infrastructure;
using FlaUI.Core.Tools;
using Xunit;

namespace ClipChopper.WinUIApp.UiTests.Tests.Playback;

[Collection("UI")]
public sealed class QueuedPlayerTests
{
    [UiTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void TwoBackwardStepsMarkTheSecondPreviousPicture(bool waitBetweenSteps)
    {
        // Arrange. At 25 fps, make the two gaps after 2000 ms last 60 ms each.
        using var folder = new TestSettingsFolder();
        var path = TestClipFixture.CreateRecording(
            folder.Path,
            "variable.mkv",
            "-f",
            "lavfi",
            "-i",
            "testsrc2=size=1920x1080:rate=25:duration=4",
            "-vf",
            @"settb=1/1000,setpts=PTS+20*eq(N\,51)+40*eq(N\,52)+20*eq(N\,53)",
            "-enc_time_base",
            "1:1000",
            "-fps_mode",
            "vfr",
            "-c:v",
            "libx264",
            "-preset",
            "ultrafast",
            "-g",
            "200"
        );
        using var app = ClipChopperApp.Launch(new AppLaunchOptions { OpenFile = path });
        app.Page.WaitUntilOpened(UiTiming.Timeout);
        var slider = app.Page.SeekSlider.Patterns.RangeValue.Pattern;
        var end = app.Page.EndFragmentButton.Patterns.Invoke.Pattern;
        var back = app.Page.StepBackwardButton.Patterns.Invoke.Pattern;
        var start = app.Page.StartFragmentButton.Patterns.Invoke.Pattern;
        const int from = 2120;

        // Act. End records the actual seek result before either step runs.
        slider.SetValue(from);
        end.Invoke();
        if (waitBetweenSteps)
        {
            WaitFor(() => app.Page.ReadRange()?.StopMs == from, "The seek did not land on the requested frame.");
        }
        back.Invoke();
        if (waitBetweenSteps)
        {
            WaitFor(() => slider.Value.Value < from, "The first step did not move.");
            Assert.Equal(2060, slider.Value.Value);
        }
        back.Invoke();
        start.Invoke();

        // Assert.
        WaitFor(() => app.Page.ReadRange()?.StartMs > 0, "Start did not move.");
        var range = app.Page.ReadRange();
        Assert.NotNull(range);
        Assert.Equal(from, range.StopMs);
        Assert.Equal(range.StartMs, slider.Value.Value);
        Assert.Equal(2000, range.StartMs);
    }

    [UiTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void MovingTheSliderAfterReplayAndStartPreservesTheMarkForSave(bool waitForStart)
    {
        // Arrange. The 4K recording gives the slider time to move while the first picture loads.
        using var folder = new TestSettingsFolder();
        var path = TestClipFixture.CreateRecording(
            folder.Path,
            "replay.mp4",
            "-f",
            "lavfi",
            "-i",
            "testsrc2=size=3840x2160:rate=8:duration=2,format=yuv444p",
            "-c:v",
            "libx264",
            "-preset",
            "ultrafast",
            "-g",
            "1"
        );
        using var app = ClipChopperApp.Launch(new AppLaunchOptions { OpenFile = path });
        app.Page.WaitUntilOpened(UiTiming.Timeout);
        var slider = app.Page.SeekSlider.Patterns.RangeValue.Pattern;
        var play = app.Page.PlayButton.Patterns.Invoke.Pattern;
        var start = app.Page.StartFragmentButton.Patterns.Invoke.Pattern;
        var save = app.Page.SaveButton.Patterns.Invoke.Pattern;
        var output = Path.Combine(folder.Path, $"Trimmed {Path.GetFileName(path)}");
        app.Page.MarkRange(500, 1500);
        const int endMs = 2000;
        app.Page.SeekTo(endMs);
        app.Page.MarkEnd(endMs);

        // Act.
        play.Invoke();
        start.Invoke();
        if (waitForStart)
        {
            WaitFor(() => app.Page.ReadRange()?.StartMs == 0, "Replay did not set Start at zero.");
        }
        slider.SetValue(1000);
        save.Invoke();

        // Assert.
        string? Notice() => app.Window.FindFirstDescendant(f => f.ByAutomationId("ExportNotice"))?.Name;
        WaitFor(
            () => Notice()?.Contains("cancelled", StringComparison.OrdinalIgnoreCase) == true ||
                File.Exists(output) && app.Page.SaveButton.IsEnabled,
            "Save did not finish."
        );
        var range = app.Page.ReadRange();
        Assert.True(File.Exists(output), $"Range {range}, slider {slider.Value.Value} ms. {Notice()}");
        Assert.Equal(0, range?.StartMs);
        Assert.Equal(endMs, ClipProbe.Duration(output) * 1000);
    }

    [UiFact]
    public void TheSliderReplacesPendingStepsInBothDirections()
    {
        // Arrange. Each backward step would decode from the beginning of the recording.
        using var folder = new TestSettingsFolder();
        var path = TestClipFixture.CreateVideoWithOneKeyFrame(folder.Path, seconds: 10);
        using var app = ClipChopperApp.Launch(new AppLaunchOptions { OpenFile = path });
        app.Page.WaitUntilOpened(UiTiming.Timeout);
        app.Page.SeekTo(9500);
        var back = app.Page.StepBackwardButton.Patterns.Invoke.Pattern;
        var forward = app.Page.StepForwardButton.Patterns.Invoke.Pattern;
        var slider = app.Page.SeekSlider.Patterns.RangeValue.Pattern;

        // Act.
        for (var i = 0; i < 30; i++)
        {
            back.Invoke();
        }
        forward.Invoke();
        slider.SetValue(1000);
        app.Page.StartFragmentButton.Patterns.Invoke.Pattern.Invoke();

        // Assert. The slider can report the target before the player reaches it.
        WaitFor(() => app.Page.ReadRange()?.StartMs == 1000, "Start waited for the superseded steps.");
    }

    [UiFact]
    public void ASliderMoveAfterAStepKeepsPlaybackPaused()
    {
        // Arrange. The first step holds the queue while the other clicks arrive.
        using var folder = new TestSettingsFolder();
        var path = TestClipFixture.CreateVideoWithOneKeyFrame(folder.Path, seconds: 10);
        using var app = ClipChopperApp.Launch(new AppLaunchOptions { OpenFile = path });
        app.Page.WaitUntilOpened(UiTiming.Timeout);
        app.Page.SeekTo(8500);
        var back = app.Page.StepBackwardButton.Patterns.Invoke.Pattern;
        var play = app.Page.PlayButton.Patterns.Invoke.Pattern;
        var forward = app.Page.StepForwardButton.Patterns.Invoke.Pattern;
        var slider = app.Page.SeekSlider.Patterns.RangeValue.Pattern;

        // Act.
        back.Invoke();
        play.Invoke();
        forward.Invoke();
        slider.SetValue(2000);
        app.Page.StartFragmentButton.Patterns.Invoke.Pattern.Invoke();

        // Assert. Wait for the queued mark before checking for further playback.
        WaitFor(() => app.Page.ReadRange()?.StartMs > 0, "Start did not move.");
        var moved = Retry.WhileFalse(() => slider.Value.Value > 2100, TimeSpan.FromMilliseconds(600), UiTiming.PollInterval);
        Assert.False(moved.Result, $"Playback continued at {slider.Value.Value} ms.");
        Assert.Equal(2000, app.Page.ReadRange()?.StartMs);
    }

    private static void WaitFor(Func<bool> condition, string message)
    {
        Retry.WhileFalse(condition, UiTiming.Timeout, UiTiming.PollInterval, throwOnTimeout: true, timeoutMessage: message);
    }
}
