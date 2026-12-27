using System.Drawing;
using ClipChopper.WinUIApp.UiTests.Driver;
using ClipChopper.WinUIApp.UiTests.Infrastructure;
using FlaUI.Core.Tools;
using Xunit;

namespace ClipChopper.WinUIApp.UiTests.Tests.Playback;

[Collection("UI")]
public sealed class FirstPictureTests
{
    public FirstPictureTests()
    {
    }

    [UiTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShowsTheFirstFrameBeforePlayback(bool withAudio)
    {
        // Arrange.
        using var clip = new BrightnessClip(seconds: 10, withAudio);
        using var app = ClipChopperApp.Launch(new AppLaunchOptions { OpenFile = clip.Path });

        // Act.
        app.Page.WaitUntilOpened(UiTiming.Timeout);

        // Assert.
        var shown = Retry.WhileFalse(() => ReadSeconds(app) is > -0.5 and < 0.5, UiTiming.Timeout, UiTiming.PollInterval);
        Assert.True(shown.Result, $"The video area does not show the first frame. It looks like second {ReadSeconds(app):F1}.");
    }

    private static double ReadSeconds(ClipChopperApp app)
    {
        using var capture = app.Capture("first-picture");
        var center = new Rectangle(capture.Width * 5 / 8, capture.Height / 3, 20, 20);
        return BrightnessClip.ReadSeconds(CaptureLuminance.Measure(capture, center).Mean);
    }
}
