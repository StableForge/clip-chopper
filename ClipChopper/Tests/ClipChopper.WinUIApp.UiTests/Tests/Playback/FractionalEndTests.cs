using ClipChopper.WinUIApp.UiTests.Driver;
using ClipChopper.WinUIApp.UiTests.Infrastructure;
using FlaUI.Core.Tools;
using Xunit;

namespace ClipChopper.WinUIApp.UiTests.Tests.Playback;

/// <summary>
/// The slider counts whole milliseconds. These recordings end between two of them.
/// </summary>
[Collection("UI")]
public sealed class FractionalEndTests
{
    [UiTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void StartAtTheSliderMaximumKeepsTheSelection(bool audioOnly)
    {
        // Arrange.
        using var folder = new TestSettingsFolder();
        using var app = Open(folder.Path, audioOnly);
        app.Page.MarkRange(TestClipFixture.StartMs, TestClipFixture.EndMs);
        var selection = app.Page.SelectionLabel.Name;

        // Act.
        SeekToMaximum(app);
        app.Page.StartFragmentButton.Patterns.Invoke.Pattern.Invoke();

        // Assert.
        // The dialog opens after the mark finishes, so an unchanged selection is not just a slow one.
        app.Page.EditMarksButton.Patterns.Invoke.Pattern.Invoke();
        WaitFor(
            () => app.Window.FindFirstDescendant(f => f.ByAutomationId("StartTime")) != null,
            "The clip times did not open."
        );
        Assert.Equal(selection, app.Page.SelectionLabel.Name);
    }

    [UiTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void EndAtTheSliderMaximumUsesTheExactDuration(bool audioOnly)
    {
        // Arrange.
        using var folder = new TestSettingsFolder();
        using var app = Open(folder.Path, audioOnly);
        var duration = EndOfSelection(app);
        app.Page.MarkRange(TestClipFixture.StartMs, TestClipFixture.EndMs);
        var earlier = EndOfSelection(app);

        // Act.
        SeekToMaximum(app);
        app.Page.EndFragmentButton.Patterns.Invoke.Pattern.Invoke();

        // Assert.
        WaitFor(() => EndOfSelection(app) != earlier, "The end mark did not move.");
        Assert.Equal(duration, EndOfSelection(app));
        Assert.Equal(TestClipFixture.StartMs, app.Page.ReadRange()?.StartMs);
    }

    [UiTheory]
    [InlineData(false, 10010)]
    [InlineData(true, 10000)]
    public void AShortLastFrameAndTheSliderMaximumHaveDifferentEndTimes(bool stepAwayAndBack, int expectedEnd)
    {
        // Arrange. At 30 fps the decoder can accept a picture within 16 ms of the target.
        using var folder = new TestSettingsFolder();
        var original = TestClipFixture.CreateRecording(folder.Path, "original.mp4",
            "-f", "lavfi", "-i", "testsrc2=size=320x180:rate=30", "-frames:v", "301",
            "-c:v", "libx264", "-bf", "0", "-video_track_timescale", "30000");
        var path = TestClipFixture.CreateRecording(folder.Path, "short.mp4",
            "-i", original, "-c", "copy", "-bsf:v", @"setts=duration=if(eq(N\,300)\,300\,DURATION)");
        using var app = ClipChopperApp.Launch(new AppLaunchOptions { OpenFile = path });
        app.Page.WaitUntilOpened(UiTiming.Timeout);
        Assert.Equal(10010, app.Page.ReadRange()?.StopMs);
        app.Page.MarkRange(TestClipFixture.StartMs, TestClipFixture.EndMs);

        // Act.
        var slider = app.Page.SeekSlider.Patterns.RangeValue.Pattern;
        slider.SetValue(slider.Maximum.Value);
        if (stepAwayAndBack)
        {
            app.Page.StepBackwardButton.Patterns.Invoke.Pattern.Invoke();
            app.Page.StepForwardButton.Patterns.Invoke.Pattern.Invoke();
        }
        app.Page.EndFragmentButton.Patterns.Invoke.Pattern.Invoke();

        // Assert.
        WaitFor(() => app.Page.ReadRange()?.StopMs > TestClipFixture.EndMs, "The end mark did not move.");
        Assert.Equal(expectedEnd, app.Page.ReadRange()?.StopMs);
    }

    [UiFact]
    public void AForwardJumpToTheLastKeyFrameMarksThatPicture()
    {
        // Arrange. Auto uses key frames for this recording. The last one is at 58 s.
        using var folder = new TestSettingsFolder();
        var path = TestClipFixture.CreateRecording(folder.Path, "keyframes.mp4",
            "-f", "lavfi", "-i", "testsrc2=size=320x180:rate=10:duration=60",
            "-c:v", "libx264", "-g", "20", "-sc_threshold", "0", "-bf", "0");
        using var app = ClipChopperApp.Launch(new AppLaunchOptions { OpenFile = path });
        app.Page.WaitUntilOpened(UiTiming.Timeout);
        app.Page.SeekTo(56000);

        // Act.
        app.Page.SeekForwardButton.Patterns.Invoke.Pattern.Invoke();
        app.Page.StartFragmentButton.Patterns.Invoke.Pattern.Invoke();

        // Assert.
        WaitFor(() => app.Page.ReadRange()?.StartMs == 58000, "Start did not use the last key frame.");
    }

    [UiFact]
    public void EndOnTheLastFrameKeepsTheTimeOfThatFrame()
    {
        // Arrange.
        using var folder = new TestSettingsFolder();
        using var app = Open(folder.Path, audioOnly: false);
        const int lastFrameMs = 10000;

        // Act.
        SeekToMaximum(app);
        app.Page.StepBackwardButton.Patterns.Invoke.Pattern.Invoke();
        app.Page.EndFragmentButton.Patterns.Invoke.Pattern.Invoke();

        // Assert.
        WaitFor(() => app.Page.ReadRange()?.StopMs <= lastFrameMs, "The end mark did not move to the last frame.");
        Assert.Equal(lastFrameMs, app.Page.ReadRange()?.StopMs);
    }

    [UiTheory]
    [InlineData(false)]
    [InlineData(true)]
    [InlineData(false, true)]
    public void PlayAtTheSliderMaximumStartsAgain(bool audioOnly, bool longClip = false)
    {
        // Arrange.
        using var folder = new TestSettingsFolder();
        using var app = Open(folder.Path, audioOnly, longClip);
        var slider = app.Page.SeekSlider.Patterns.RangeValue.Pattern;
        SeekToMaximum(app);

        // Act.
        app.Page.PlayButton.Patterns.Invoke.Pattern.Invoke();

        // Assert.
        WaitFor(() => slider.Value.Value is > 200 and < 5000, "Play did not start the clip again.");
    }

    private static ClipChopperApp Open(string folder, bool audioOnly, bool longClip = false)
    {
        string[] arguments = audioOnly
            ? ["-f", "lavfi", "-i", "sine=frequency=440:sample_rate=48000", "-t", "10.0333333", "-c:a", "aac"]
            : ["-f", "lavfi", "-i", "testsrc2=size=640x360:rate=30", "-frames:v", longClip ? "1811" : "301", "-c:v", "libx264", "-pix_fmt", "yuv420p", "-g", "30", "-bf", "0"];
        var path = TestClipFixture.CreateRecording(folder, "fractional-end.mp4", arguments);
        var app = ClipChopperApp.Launch(new AppLaunchOptions { OpenFile = path });
        try
        {
            app.Page.WaitUntilOpened(UiTiming.Timeout);
            // The selection covers the whole recording and shows its exact length.
            var end = decimal.Parse(EndOfSelection(app).Split(':')[^1], System.Globalization.CultureInfo.InvariantCulture);
            Assert.True(end * 1000 % 1 != 0, $"The recording ends on a whole millisecond: {end} s.");
            return app;
        }
        catch
        {
            app.Dispose();
            throw;
        }
    }

    private static void SeekToMaximum(ClipChopperApp app)
    {
        app.Page.SeekTo((int)app.Page.SeekSlider.Patterns.RangeValue.Pattern.Maximum.Value);
    }

    private static string EndOfSelection(ClipChopperApp app) => app.Page.SelectionLabel.Name.Split(' ')[^1];

    private static void WaitFor(Func<bool> condition, string message)
    {
        Retry.WhileFalse(condition, UiTiming.Timeout, UiTiming.PollInterval, throwOnTimeout: true, timeoutMessage: message);
    }
}
