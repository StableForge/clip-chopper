using ClipChopper.WinUIApp.UiTests.Driver;
using ClipChopper.WinUIApp.UiTests.Infrastructure;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;
using Xunit;

namespace ClipChopper.WinUIApp.UiTests.Tests.Playback;

/// <summary>
/// These recordings report 25 fps, but their pictures are not always 40 ms apart.
/// </summary>
[Collection("UI")]
public sealed class UnevenFrameTests
{
    private const string OneMissingFrame = @"select=not(eq(n\,51))";
    private const string LongGapBeforeAKeyFrame = @"select=not(between(n\,20\,49))";
    private const string HalfAFrameLateFromTwoSeconds = @"setpts=PTS+gte(N\,50)*20";
    private const string FasterFromTwoSeconds = @"setpts=if(lt(N\,50)\,N*40\,2000+(N-50)*25)";

    [UiTheory]
    [InlineData(1, 2000)]
    [InlineData(2, 1960)]
    public void QueuedStepsCrossAMissingPictureAndResumePlayback(int steps, int expectedMs)
    {
        // Arrange.
        using var folder = new TestSettingsFolder();
        var path = TestClipFixture.CreateRecording(folder.Path, "missing.mkv",
            "-f", "lavfi", "-i", "testsrc2=size=640x360:rate=25:duration=4", "-vf", OneMissingFrame,
            "-fps_mode", "vfr", "-c:v", "libx264", "-preset", "ultrafast", "-g", "200");
        using var app = Open(path);
        app.Page.SeekTo(2080);
        var back = app.Page.StepBackwardButton.Patterns.Invoke.Pattern;
        var slider = app.Page.SeekSlider.Patterns.RangeValue.Pattern;

        // Act.
        for (var i = 0; i < steps; i++)
        {
            back.Invoke();
        }
        app.Page.StartFragmentButton.Patterns.Invoke.Pattern.Invoke();
        app.Page.PlayButton.Patterns.Invoke.Pattern.Invoke();

        // Assert.
        Retry.WhileFalse(() => app.Page.ReadRange()?.StartMs > 0, UiTiming.Timeout, UiTiming.PollInterval);
        Assert.Equal(expectedMs, app.Page.ReadRange()?.StartMs);
        Retry.WhileFalse(() => slider.Value.Value > 2200, UiTiming.Timeout, UiTiming.PollInterval, throwOnTimeout: true);
    }

    [UiTheory]
    [InlineData(@"setpts=if(lt(N\,51)\,N*40\,if(eq(N\,51)\,2015\,(N-1)*40))", 2040, 2015, 2000)]
    [InlineData(@"setpts=if(lt(N\,50)\,N*40\,2000+(N-50)*20)", 2040, 2020, 2000, true)]
    [InlineData(@"setpts=PTS+39*eq(N\,59)", 2440, 2400, 2399)]
    [InlineData(OneMissingFrame, 2080, 2000, 1960)]
    [InlineData(LongGapBeforeAKeyFrame, 2000, 760, 720)]
    [InlineData(HalfAFrameLateFromTwoSeconds, 2140, 2100, 2060)]
    [InlineData(FasterFromTwoSeconds, 2075, 2050, 2025)]
    public void EachBackwardStepShowsThePreviousPicture(string filter, int start, int previous, int beforePrevious, bool stepToStart = false)
    {
        // Arrange.
        using var folder = new TestSettingsFolder();
        var path = TestClipFixture.CreateRecording(folder.Path, "uneven.mkv",
            "-f", "lavfi", "-i", "testsrc2=size=640x360:rate=25:duration=4", "-vf", "settb=1/1000," + filter,
            "-fps_mode", "passthrough", "-enc_time_base", "1:1000", "-c:v", "libx264", "-preset", "ultrafast", "-g", "20");
        using var app = Open(path);
        if (stepToStart)
        {
            // A direct seek can land half a nominal frame early.
            app.Page.SeekTo(beforePrevious);
            StepAndMark(app, app.Page.StepForwardButton, previous);
            StepAndMark(app, app.Page.StepForwardButton, start);
        }
        else
        {
            app.Page.SeekTo(start);
        }

        // Act and assert.
        StepAndMark(app, app.Page.StepBackwardButton, previous);
        StepAndMark(app, app.Page.StepBackwardButton, beforePrevious);
        StepAndMark(app, app.Page.StepForwardButton, previous);
    }

    [UiFact]
    public void SteppingBackFromTheEndSkipsTheSoundAfterTheLastPicture()
    {
        // Arrange.
        using var folder = new TestSettingsFolder();
        var path = TestClipFixture.CreateRecording(folder.Path, "long-sound.mkv",
            "-f", "lavfi", "-i", "testsrc2=size=640x360:rate=25:duration=3", "-f", "lavfi", "-i", "sine=duration=4",
            "-c:v", "libx264", "-preset", "ultrafast", "-c:a", "aac");
        const int lastPicture = 2960;
        using var app = Open(path);
        app.Page.SeekTo((int)app.Page.SeekSlider.Patterns.RangeValue.Pattern.Maximum.Value);

        // Act and assert.
        StepAndMark(app, app.Page.StepBackwardButton, lastPicture);
    }

    [UiFact]
    public void SteppingBackFromALateFirstPictureStaysThere()
    {
        // Arrange.
        using var folder = new TestSettingsFolder();
        var path = TestClipFixture.CreateRecording(folder.Path, "late-picture.mkv",
            "-f", "lavfi", "-i", "testsrc2=size=640x360:rate=25:duration=4", "-f", "lavfi", "-i", "sine=duration=4",
            "-vf", @"select=gte(n\,10)", "-fps_mode", "vfr", "-c:v", "libx264", "-preset", "ultrafast", "-c:a", "aac");
        const int firstPicture = 400;
        using var app = Open(path);
        app.Page.SeekTo(firstPicture);

        // Act and assert.
        StepAndMark(app, app.Page.StepBackwardButton, firstPicture);
        StepAndMark(app, app.Page.StepForwardButton, firstPicture + 40);
    }

    private static ClipChopperApp Open(string path)
    {
        var app = ClipChopperApp.Launch(new AppLaunchOptions { OpenFile = path });
        try
        {
            app.Page.WaitUntilOpened(UiTiming.Timeout);
            return app;
        }
        catch
        {
            app.Dispose();
            throw;
        }
    }

    private static void StepAndMark(ClipChopperApp app, AutomationElement step, int expectedMs)
    {
        step.Patterns.Invoke.Pattern.Invoke();
        // The mark waits for the step and records the time of the picture on screen.
        app.Page.StartFragmentButton.Patterns.Invoke.Pattern.Invoke();
        Retry.WhileFalse(() => app.Page.ReadRange()?.StartMs == expectedMs, UiTiming.Timeout, UiTiming.PollInterval);
        Assert.Equal(expectedMs, app.Page.ReadRange()?.StartMs);
    }
}
