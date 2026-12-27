using System.Diagnostics;
using ClipChopper.WinUIApp.UiTests.Driver;
using ClipChopper.WinUIApp.UiTests.Infrastructure;
using FlaUI.Core.Tools;
using Xunit;

namespace ClipChopper.WinUIApp.UiTests.Tests.Playback;

[Collection("UI")]
public sealed class ReplayTests
{
    private readonly TestClipFixture _clip;

    public ReplayTests(TestClipFixture clip)
    {
        _clip = clip;
    }

    [UiFact]
    public void CancellingReplayKeepsTheFirstPictureAvailableForStart()
    {
        // Arrange.
        using var app = _clip.OpenInApp();
        app.Page.MarkRange(TestClipFixture.StartMs, TestClipFixture.EndMs);
        app.Page.SeekTo(10000);
        var play = app.Page.PlayButton.Patterns.Invoke.Pattern;

        // Act.
        play.Invoke();
        play.Invoke();
        app.Page.StartFragmentButton.Patterns.Invoke.Pattern.Invoke();

        // Assert. The second click can arrive just after playback starts.
        WaitFor(() => app.Page.ReadRange()?.StartMs < 500, "Start could not use the first picture after cancelling replay.");
        Assert.Equal(TestClipFixture.EndMs, app.Page.ReadRange()?.StopMs);
    }

    [UiFact]
    public void PlayStartsAgainAfterTheClipEnds()
    {
        // Arrange.
        using var app = _clip.OpenInApp();
        var slider = app.Page.SeekSlider.Patterns.RangeValue.Pattern;
        app.Page.SeekTo(9000);
        app.Page.PlayButton.Patterns.Invoke.Pattern.Invoke();
        WaitFor(() => slider.Value.Value > 9900, "The clip did not reach its end.");
        Thread.Sleep(500);

        // Act.
        app.Page.PlayButton.Patterns.Invoke.Pattern.Invoke();

        // Assert.
        WaitFor(() => slider.Value.Value is > 200 and < 5000, "Play did not start the clip again.");
    }

    [UiFact]
    public void PlayAfterSeekingToTheExactEndStartsAgain()
    {
        // Arrange.
        using var app = _clip.OpenInApp();
        var slider = app.Page.SeekSlider.Patterns.RangeValue.Pattern;
        app.Page.SeekTo(10000);

        // Act.
        app.Page.PlayButton.Patterns.Invoke.Pattern.Invoke();

        // Assert.
        WaitFor(() => slider.Value.Value is > 200 and < 5000, "Play did not restart from the selected endpoint.");
    }

    [UiFact]
    public void PlayAfterSeekingAwayFromTheEndKeepsTheRequestedPosition()
    {
        // Arrange.
        using var folder = new TestSettingsFolder();
        var path = TestClipFixture.CreateVideoWithOneKeyFrame(folder.Path, seconds: 10);
        using var app = ClipChopperApp.Launch(new AppLaunchOptions { OpenFile = path });
        app.Page.WaitUntilOpened(UiTiming.Timeout);
        var slider = app.Page.SeekSlider.Patterns.RangeValue.Pattern;
        var play = app.Page.PlayButton.Patterns.Invoke.Pattern;
        app.Page.SeekTo(9000);
        play.Invoke();
        WaitFor(() => slider.Value.Value > 9900, "The clip did not reach its end.");
        Thread.Sleep(500);

        // Act.
        const int target = 6000;
        slider.SetValue(target);
        play.Invoke();

        // Assert.
        WaitFor(() => Math.Abs(slider.Value.Value - target) > 200, "Playback did not resume.");
        Assert.True(slider.Value.Value > target, $"Playback started at {slider.Value.Value} ms.");
    }

    [UiFact]
    public void RefreshStopsPlaybackWhenTheSelectedFileDisappears()
    {
        // Arrange.
        using var media = new TestSettingsFolder();
        var link = Path.Combine(media.Path, "videos");
        var target = Path.GetDirectoryName(_clip.ClipPath);
        Assert.NotNull(target);
        var command = new ProcessStartInfo("cmd.exe") { ArgumentList = { "/c", "mklink", "/J", link, target } };
        var result = MediaTool.Run(command, "folder link", UiTiming.Timeout);
        Assert.True(result.ExitCode == 0, result.Error);
        var options = new AppLaunchOptions { OpenFile = Path.Combine(link, _clip.FileName) };
        using var app = ClipChopperApp.Launch(options);
        app.Page.WaitUntilOpened(UiTiming.Timeout);
        var slider = app.Page.SeekSlider.Patterns.RangeValue.Pattern;
        app.Page.PlayButton.Patterns.Invoke.Pattern.Invoke();
        WaitFor(() => slider.Value.Value > 0, "The clip did not start.");

        // Act.
        Directory.Delete(link);
        Directory.CreateDirectory(link);
        app.Page.RefreshButton.Patterns.Invoke.Pattern.Invoke();

        // Assert.
        WaitFor(() => app.Page.ReadRange() == null, "Refresh kept the missing file selected.");
        WaitFor(() => !app.Page.PlayButton.IsEnabled, "Refresh left the missing clip playing.");
        Assert.False(app.Page.SeekSlider.IsEnabled);
    }

    private static void WaitFor(Func<bool> condition, string message)
    {
        Retry.WhileFalse(condition, UiTiming.Timeout, UiTiming.PollInterval, throwOnTimeout: true, timeoutMessage: message);
    }
}
