using ClipChopper.WinUIApp.UiTests.Driver;
using ClipChopper.WinUIApp.UiTests.Infrastructure;
using FlaUI.Core.Tools;
using Xunit;

namespace ClipChopper.WinUIApp.UiTests.Tests.Playback;

[Collection("UI")]
public sealed class SeekTimeoutTests
{
    private const int TargetMs = 16000;
    // The slow picture arrives long after the editor stops waiting for it.
    private static readonly TimeSpan SlowSeek = TimeSpan.FromSeconds(90);

    [UiFact]
    public void MarksWaitForAPictureAfterASeekTimesOut()
    {
        // Arrange.
        using var folder = new TestSettingsFolder();
        var path = TestClipFixture.CreateSlowVideo(folder.Path);
        using var app = ClipChopperApp.Launch(new AppLaunchOptions { OpenFile = path });
        app.Page.WaitUntilOpened(SlowSeek);
        var original = app.Page.ReadRange();
        var slider = app.Page.SeekSlider.Patterns.RangeValue.Pattern;
        var step = app.Page.StepForwardButton.Patterns.Invoke.Pattern;
        var end = app.Page.EndFragmentButton.Patterns.Invoke.Pattern;

        // Act.
        slider.SetValue(TargetMs);
        step.Invoke();
        end.Invoke();

        // Assert.
        WaitFor(() => app.Window.FindFirstDescendant(f => f.ByAutomationId("CloseButton")) != null, "The slow seek did not time out.");
        app.Page.SaveButton.Patterns.Invoke.Pattern.Invoke();
        WaitFor(
            () => app.Window.FindFirstDescendant(f => f.ByAutomationId("ExportNotice")) != null || app.Page.ReadRange() != original,
            "Save did not react to the missing mark."
        );
        Assert.Equal(original, app.Page.ReadRange());
        var reason = app.Window.FindFirstDescendant(f => f.ByAutomationId("ExportNotice"));
        Assert.NotNull(reason);
        Assert.Contains("Edit clip times", reason.Name);
        Assert.Equal(path, Assert.Single(Directory.GetFiles(folder.Path)));

        // The next step shows a real frame, so the end mark works again.
        step.Invoke();
        end.Invoke();
        WaitFor(() => app.Page.ReadRange() != original, "The end mark did not recover.");
        const double frameMs = 1000d / 60;
        Assert.InRange(app.Page.ReadRange()?.StopMs ?? 0, TargetMs + frameMs - 5, TargetMs + frameMs + 5);
    }

    [UiFact]
    public void StepsWorkAgainAfterASeekTimesOut()
    {
        // Arrange.
        using var folder = new TestSettingsFolder();
        var path = TestClipFixture.CreateSlowVideo(folder.Path);
        using var app = ClipChopperApp.Launch(new AppLaunchOptions { OpenFile = path });
        app.Page.WaitUntilOpened(SlowSeek);
        var slider = app.Page.SeekSlider.Patterns.RangeValue.Pattern;
        var step = app.Page.StepForwardButton.Patterns.Invoke.Pattern;
        slider.SetValue(TargetMs);
        step.Invoke();
        WaitFor(() => app.Window.FindFirstDescendant(f => f.ByAutomationId("CloseButton")) != null, "The slow seek did not time out.");

        // Act.
        // No other command separates this click from the step that the timeout dropped.
        step.Invoke();

        // Assert.
        // The seek itself lands within half a frame of the target.
        const double frameMs = 1000d / 60;
        WaitFor(() => slider.Value.Value > TargetMs + (frameMs / 2), "The second step was lost.");
    }

    [UiFact]
    public void MarksClickedBeforeTheTimeoutDoNotUseALaterPicture()
    {
        // Arrange.
        using var folder = new TestSettingsFolder();
        var path = TestClipFixture.CreateSlowVideo(folder.Path);
        using var app = ClipChopperApp.Launch(new AppLaunchOptions { OpenFile = path });
        app.Page.WaitUntilOpened(SlowSeek);
        var original = app.Page.ReadRange();
        var slider = app.Page.SeekSlider.Patterns.RangeValue.Pattern;
        var jump = app.Page.SeekBackwardButton.Patterns.Invoke.Pattern;
        var step = app.Page.StepForwardButton.Patterns.Invoke.Pattern;
        var end = app.Page.EndFragmentButton.Patterns.Invoke.Pattern;

        // Act.
        // The timeout drops the jump. The step then shows a frame that the user did not ask for.
        slider.SetValue(TargetMs);
        jump.Invoke();
        step.Invoke();
        end.Invoke();
        app.Page.SaveButton.Patterns.Invoke.Pattern.Invoke();

        // Assert.
        WaitFor(
            () => app.Window.FindFirstDescendant(f => f.ByAutomationId("ExportNotice")) != null || app.Page.ReadRange() != original,
            "Save did not react to the missing mark."
        );
        Assert.Equal(original, app.Page.ReadRange());
        Assert.True(slider.Value.Value > TargetMs, $"The step did not run. The player is at {slider.Value.Value} ms.");
        Assert.Equal(path, Assert.Single(Directory.GetFiles(folder.Path)));
    }

    private static void WaitFor(Func<bool> condition, string message)
    {
        Retry.WhileFalse(condition, SlowSeek, UiTiming.PollInterval, throwOnTimeout: true, timeoutMessage: message);
    }
}
