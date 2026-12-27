using System.Diagnostics;
using ClipChopper.WinUIApp.UiTests.Driver;
using ClipChopper.WinUIApp.UiTests.Infrastructure;
using FlaUI.Core.Definitions;
using FlaUI.Core.Tools;
using Xunit;

namespace ClipChopper.WinUIApp.UiTests.Tests.Playback;

[Collection("UI")]
public sealed class FrameStepTests
{
    private const double FrameMs = 1000d / 30;
    private const double SlowClipFrameMs = 1000d / 60;
    private readonly TestClipFixture _clip;

    public FrameStepTests(TestClipFixture clip)
    {
        _clip = clip;
    }

    [UiTheory]
    [InlineData(1, 0)]
    [InlineData(7, 0)]
    [InlineData(7, 2)]
    public void AMarkUsesTheFrameThatQuickStepsReach(int back, int forward)
    {
        // Arrange.
        const int start = 5000;
        using var app = _clip.OpenInApp();
        app.Page.SeekTo(start);
        var backward = app.Page.StepBackwardButton.Patterns.Invoke.Pattern;
        var onward = app.Page.StepForwardButton.Patterns.Invoke.Pattern;

        // Act.
        for (var i = 0; i < back; i++)
        {
            backward.Invoke();
        }
        for (var i = 0; i < forward; i++)
        {
            onward.Invoke();
        }
        app.Page.StartFragmentButton.Patterns.Invoke.Pattern.Invoke();

        // Assert.
        var marked = Retry.WhileFalse(
            () => app.Page.ReadRange() is { StartMs: > 0 },
            UiTiming.Timeout,
            UiTiming.PollInterval
        );
        Assert.True(marked.Result, "The editor did not set the start mark.");
        var expected = start - ((back - forward) * FrameMs);
        var range = app.Page.ReadRange();
        Assert.NotNull(range);
        Assert.InRange(range.StartMs, expected - 5, expected + 5);
    }

    [UiFact]
    public void AudioOnlyFilesAllowPlaybackButHaveNoFramesToStepOrSave()
    {
        // Arrange.
        using var folder = new TestSettingsFolder();
        var path = _clip.CreateAudioOnlyCopy(folder.Path);
        using var app = ClipChopperApp.Launch(new AppLaunchOptions { OpenFile = path });
        app.Page.WaitUntilAudioTracksLoaded(UiTiming.Timeout);

        // Act.
        app.Page.PlayButton.Patterns.Invoke.Pattern.Invoke();

        // Assert.
        Retry.WhileFalse(
            () => app.Page.SeekSlider.Patterns.RangeValue.Pattern.Value.Value > 0,
            UiTiming.Timeout,
            UiTiming.PollInterval,
            throwOnTimeout: true
        );
        Assert.False(app.Page.StepBackwardButton.IsEnabled);
        Assert.False(app.Page.StepForwardButton.IsEnabled);
        Assert.False(app.Page.TakeSnapshotButton.IsEnabled);
    }

    [UiFact]
    public void PlayWaitsForTheStepAndMarkWithoutBlockingTheWindow()
    {
        // Arrange.
        using var folder = new TestSettingsFolder();
        var path = TestClipFixture.CreateVideoWithOneKeyFrame(folder.Path, seconds: 10);
        using var app = ClipChopperApp.Launch(new AppLaunchOptions { OpenFile = path });
        app.Page.WaitUntilOpened(UiTiming.Timeout);
        const int start = 8500;
        app.Page.SeekTo(start);
        var backward = app.Page.StepBackwardButton.Patterns.Invoke.Pattern;
        var mark = app.Page.StartFragmentButton.Patterns.Invoke.Pattern;
        var play = app.Page.PlayButton.Patterns.Invoke.Pattern;
        var slider = app.Page.SeekSlider.Patterns.RangeValue.Pattern;

        // Act.
        var clock = Stopwatch.StartNew();
        backward.Invoke();
        mark.Invoke();
        play.Invoke();
        _ = app.Page.PlayButton.IsEnabled;
        var answered = clock.Elapsed;

        // Assert.
        Retry.WhileFalse(
            () => app.Page.ReadRange() is { StartMs: > 0 },
            UiTiming.Timeout,
            UiTiming.PollInterval,
            throwOnTimeout: true
        );
        Assert.True(answered < clock.Elapsed / 2, $"Play blocked the window for {answered}.");
        var range = app.Page.ReadRange();
        Assert.NotNull(range);
        var expected = start - SlowClipFrameMs;
        Assert.InRange(range.StartMs, expected - 5, expected + 5);
        Retry.WhileFalse(() => slider.Value.Value > start, UiTiming.Timeout, UiTiming.PollInterval, throwOnTimeout: true);
    }

    [UiTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void SliderSeekBetweenMarksAffectsOnlyTheLaterMark(bool setEndBeforeSeek)
    {
        // Arrange.
        using var folder = new TestSettingsFolder();
        var path = TestClipFixture.CreateVideoWithOneKeyFrame(folder.Path, seconds: 10);
        using var app = ClipChopperApp.Launch(new AppLaunchOptions { OpenFile = path });
        app.Page.WaitUntilOpened(UiTiming.Timeout);
        const int start = 9500;
        const int target = 2000;
        app.Page.SeekTo(start);
        var backward = app.Page.StepBackwardButton.Patterns.Invoke.Pattern;
        var endMark = app.Page.EndFragmentButton.Patterns.Invoke.Pattern;
        var slider = app.Page.SeekSlider.Patterns.RangeValue.Pattern;
        var startMark = app.Page.StartFragmentButton.Patterns.Invoke.Pattern;

        // Act.
        backward.Invoke();
        if (setEndBeforeSeek)
        {
            endMark.Invoke();
        }
        slider.SetValue(target);
        startMark.Invoke();

        // Assert.
        Retry.WhileFalse(
            () => app.Page.ReadRange() is { StartMs: > 0 },
            UiTiming.Timeout,
            UiTiming.PollInterval,
            throwOnTimeout: true
        );
        var range = app.Page.ReadRange();
        Assert.NotNull(range);
        Assert.Equal(target, range.StartMs);
        if (setEndBeforeSeek)
        {
            var expectedEnd = start - SlowClipFrameMs;
            Assert.InRange(range.StopMs, expectedEnd - 5, expectedEnd + 5);
        }
    }

    [UiFact]
    public void SeekButtonsDoNotChangeAnEarlierMark()
    {
        // Arrange.
        using var folder = new TestSettingsFolder();
        var path = TestClipFixture.CreateVideoWithOneKeyFrame(folder.Path, seconds: 10);
        using var app = ClipChopperApp.Launch(new AppLaunchOptions { OpenFile = path });
        app.Page.WaitUntilOpened(UiTiming.Timeout);
        const int start = 9500;
        app.Page.SeekTo(start);
        var step = app.Page.StepBackwardButton.Patterns.Invoke.Pattern;
        var mark = app.Page.EndFragmentButton.Patterns.Invoke.Pattern;
        var back = app.Page.SeekBackwardButton.Patterns.Invoke.Pattern;
        var forward = app.Page.SeekForwardButton.Patterns.Invoke.Pattern;
        var slider = app.Page.SeekSlider.Patterns.RangeValue.Pattern;

        // Act.
        step.Invoke();
        mark.Invoke();
        back.Invoke();

        // Assert.
        var expected = start - SlowClipFrameMs;
        Retry.WhileFalse(
            () => slider.Value.Value < expected - MainWindowPage.FrameToleranceMs && app.Page.ReadRange()?.StopMs < start,
            UiTiming.Timeout,
            UiTiming.PollInterval,
            throwOnTimeout: true
        );
        var range = app.Page.ReadRange();
        Assert.NotNull(range);
        Assert.InRange(range.StopMs, expected - 5, expected + 5);
        var earlier = slider.Value.Value;
        forward.Invoke();
        Retry.WhileFalse(() => slider.Value.Value > earlier, UiTiming.Timeout, UiTiming.PollInterval, throwOnTimeout: true);
        Assert.Equal(range, app.Page.ReadRange());
    }

    [UiFact]
    public void StepAndMarkWaitForTheLastOfTwoQuickSeeks()
    {
        // Arrange.
        using var folder = new TestSettingsFolder();
        var path = TestClipFixture.CreateVideoWithOneKeyFrame(folder.Path, seconds: 10);
        using var app = ClipChopperApp.Launch(new AppLaunchOptions { OpenFile = path });
        app.Page.WaitUntilOpened(UiTiming.Timeout);
        var slider = app.Page.SeekSlider.Patterns.RangeValue.Pattern;
        var step = app.Page.StepForwardButton.Patterns.Invoke.Pattern;
        var mark = app.Page.StartFragmentButton.Patterns.Invoke.Pattern;
        const int target = 2000;

        // Act.
        slider.SetValue(9500);
        slider.SetValue(target);
        step.Invoke();
        mark.Invoke();

        // Assert.
        Retry.WhileFalse(
            () => app.Page.ReadRange() is { StartMs: > 0 },
            UiTiming.Timeout,
            UiTiming.PollInterval,
            throwOnTimeout: true
        );
        var expected = target + SlowClipFrameMs;
        var range = app.Page.ReadRange();
        Assert.NotNull(range);
        Assert.InRange(range.StartMs, expected - 5, expected + 5);
        Assert.InRange(slider.Value.Value, expected - 5, expected + 5);
    }

    [UiFact]
    public void MarkDuringPlaybackUsesThePictureAfterAKeyFrameSeek()
    {
        // Arrange.
        using var folder = new TestSettingsFolder();
        var path = TestClipFixture.CreateVideoWithOneKeyFrame(folder.Path, seconds: 65, frameRate: 10);
        using var app = ClipChopperApp.Launch(new AppLaunchOptions { OpenFile = path });
        app.Page.WaitUntilOpened(UiTiming.Timeout);
        var slider = app.Page.SeekSlider.Patterns.RangeValue.Pattern;
        var mark = app.Page.StartFragmentButton.Patterns.Invoke.Pattern;
        app.Page.PlayButton.Patterns.Invoke.Pattern.Invoke();
        Retry.WhileFalse(() => slider.Value.Value >= 700, UiTiming.Timeout, UiTiming.PollInterval, throwOnTimeout: true);
        mark.Invoke();
        Retry.WhileFalse(
            () => app.Page.ReadRange()?.StartMs >= 700,
            UiTiming.Timeout,
            UiTiming.PollInterval,
            throwOnTimeout: true
        );
        var earlier = app.Page.ReadRange();

        // Act.
        slider.SetValue(2000);
        mark.Invoke();

        // Assert.
        // Auto seeks to the only key frame, at zero. Allow the player to advance a few frames.
        Retry.WhileFalse(() => slider.Value.Value < 500, UiTiming.Timeout, UiTiming.PollInterval, throwOnTimeout: true);
        Retry.WhileFalse(() => app.Page.ReadRange() != earlier, UiTiming.Timeout, UiTiming.PollInterval, throwOnTimeout: true);
        var range = app.Page.ReadRange();
        Assert.NotNull(range);
        Assert.InRange(range.StartMs, 0, 499);
    }

    [UiFact]
    public void SavingAtTheEndReplacesAnEarlierEndMark()
    {
        // Arrange.
        using var clip = new TestClipFixture(twoAudioTracks: false);
        using var app = clip.OpenInApp();
        app.Page.SeekTo(TestClipFixture.EndMs);
        app.Page.MarkEnd(TestClipFixture.EndMs);
        var folder = Path.GetDirectoryName(clip.ClipPath);
        Assert.NotNull(folder);
        var output = Path.Combine(folder, $"Trimmed {clip.FileName}");
        const int endMs = 10000;

        // Act.
        app.Page.SeekTo(endMs);
        app.Page.EndFragmentButton.Patterns.Invoke.Pattern.Invoke();
        app.Page.SaveButton.Patterns.Invoke.Pattern.Invoke();

        // Assert.
        Retry.WhileFalse(
            () => File.Exists(output) && app.Page.SaveButton.IsEnabled,
            UiTiming.Timeout,
            UiTiming.PollInterval,
            throwOnTimeout: true
        );
        var duration = ClipProbe.Duration(output) * 1000;
        Assert.InRange(Math.Abs(duration - endMs), 0, MainWindowPage.FrameToleranceMs);
        Assert.Equal(endMs, app.Page.ReadRange()?.StopMs);
    }

    [UiFact]
    public void BackwardSeekRecoversFromAMissingLastFrame()
    {
        using var app = _clip.OpenInApp();
        app.Page.SeekTo(TestClipFixture.EndMs);
        app.Page.MarkStart(TestClipFixture.EndMs);
        app.Page.SeekTo(9999);
        app.Page.SeekBackwardButton.Patterns.Invoke.Pattern.Invoke();
        app.Page.StartFragmentButton.Patterns.Invoke.Pattern.Invoke();

        Retry.WhileFalse(
            () => app.Page.ReadRange()?.StartMs < TestClipFixture.EndMs,
            UiTiming.Timeout,
            UiTiming.PollInterval,
            throwOnTimeout: true
        );
    }

    [UiTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void FailedEndMarkCannotSaveThePreviousRange(bool rejectAnotherMark)
    {
        // Arrange.
        using var clip = new TestClipFixture(twoAudioTracks: false);
        using var app = clip.OpenInApp();
        app.Page.SeekTo(TestClipFixture.EndMs);
        app.Page.MarkEnd(TestClipFixture.EndMs);
        var folder = Path.GetDirectoryName(clip.ClipPath);
        Assert.NotNull(folder);
        var output = Path.Combine(folder, $"Trimmed {clip.FileName}");

        // Act.
        // No frame starts in the last millisecond of this recording.
        app.Page.SeekTo(9999);
        app.Page.EndFragmentButton.Patterns.Invoke.Pattern.Invoke();
        if (rejectAnotherMark)
        {
            app.Page.SeekTo(0);
            app.Page.EndFragmentButton.Patterns.Invoke.Pattern.Invoke();
        }
        // Moving the playhead again lets the failed mark finish before Save.
        const int correctedEnd = 5000;
        app.Page.SeekTo(correctedEnd);
        app.Page.SaveButton.Patterns.Invoke.Pattern.Invoke();

        // Assert.
        Retry.WhileFalse(
            () => app.Window.FindFirstDescendant(f => f.ByAutomationId("ExportNotice")) is { } notice &&
                notice.Name.Contains("cancelled", StringComparison.OrdinalIgnoreCase) ||
                File.Exists(output) && app.Page.SaveButton.IsEnabled,
            UiTiming.Timeout,
            UiTiming.PollInterval,
            throwOnTimeout: true
        );
        Assert.False(File.Exists(output), "Save used the previous end mark.");
        var reason = app.Window.FindFirstDescendant(f => f.ByAutomationId("ExportNotice"));
        Assert.NotNull(reason);
        Assert.Equal("Export cancelled. Set End again or use Edit clip times.", reason.Name);
        Assert.Equal(TestClipFixture.EndMs, app.Page.ReadRange()?.StopMs);
        app.Page.MarkEnd(correctedEnd);
        Retry.WhileTrue(
            () => app.Window.FindFirstDescendant(f => f.ByAutomationId("ExportNotice")) != null,
            UiTiming.Timeout,
            UiTiming.PollInterval,
            throwOnTimeout: true,
            timeoutMessage: "The notice stayed after the correction."
        );
        app.Page.SaveButton.Patterns.Invoke.Pattern.Invoke();
        Retry.WhileFalse(
            () => File.Exists(output) && app.Page.SaveButton.IsEnabled,
            UiTiming.Timeout,
            UiTiming.PollInterval,
            throwOnTimeout: true
        );
        Assert.InRange(ClipProbe.Duration(output) * 1000, correctedEnd, correctedEnd + 100);
    }

    [UiTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void AdvancedSaveNamesTheMarksUntilTheUserConfirmsTheTimes(bool showAnotherStatus)
    {
        // Arrange.
        using var settings = new TestSettingsFolder();
        using var app = _clip.OpenInAppWithSettings(settings.Path);
        var draft = app.OpenAdvancedSave();
        string? Notice() => app.Window.FindFirstDescendant(f => f.ByAutomationId("ExportNotice"))?.Name;
        // No frame starts in the last millisecond of this recording.
        app.Page.SeekTo(9999);
        app.Page.StartFragmentButton.Patterns.Invoke.Pattern.Invoke();
        app.Page.EndFragmentButton.Patterns.Invoke.Pattern.Invoke();

        // Act and assert.
        draft.TrySave();
        const string both = "Export cancelled. Set Start and End again or use Edit clip times.";
        Assert.Equal(both, draft.WaitForText("SaveStatus"));
        Assert.Equal(both, Notice());

        app.Page.SeekTo(TestClipFixture.StartMs);
        app.Page.MarkStart(TestClipFixture.StartMs);
        const string end = "Export cancelled. Set End again or use Edit clip times.";
        WaitFor(() => Notice() == end && draft.WaitForText("SaveStatus") == end, "The notice still names the corrected mark.");
        if (showAnotherStatus)
        {
            draft.SaveAsDefault();
        }

        app.Page.EditMarksButton.Patterns.Invoke.Pattern.Invoke();
        WaitFor(() => app.Window.FindFirstDescendant(f => f.ByAutomationId("EndTime")) != null, "The clip times did not open.");
        app.Window.FindFirstDescendant(f => f.ByAutomationId("PrimaryButton"))?.Patterns.Invoke.Pattern.Invoke();
        WaitFor(() => Notice() == null, "The notice stayed after the user confirmed the times.");
        Assert.Equal(showAnotherStatus, draft.ShowsSaveStatus);
    }

    [UiFact]
    public void ASlowSeekExplainsWhatToDo()
    {
        // Arrange.
        using var folder = new TestSettingsFolder();
        var path = TestClipFixture.CreateSlowVideo(folder.Path);
        using var app = ClipChopperApp.Launch(new AppLaunchOptions { OpenFile = path });
        app.Page.WaitUntilOpened(UiTiming.Timeout);
        var slider = app.Page.SeekSlider.Patterns.RangeValue.Pattern;
        const int target = 12000;

        // Act.
        slider.SetValue(target);
        app.Page.EndFragmentButton.Patterns.Invoke.Pattern.Invoke();
        WaitFor(() => app.Window.FindFirstDescendant(f => f.ByAutomationId("CloseButton")) != null, "The slow seek did not time out.");
        var texts = app.Window.FindAllDescendants(f => f.ByControlType(ControlType.Text)).Select(text => text.Name).ToArray();

        // Assert.
        // The editor cannot close cleanly while it still decodes. The nearest frame is a few milliseconds away.
        WaitFor(() => slider.Value.Value is > 0 and not target, "The picture did not arrive.");
        Assert.Contains("Your last action was skipped. Wait for this position to load and try again, or choose another position.", texts);
    }

    [UiFact]
    public void SteppingBackFromTheEndShowsTheLastFrame()
    {
        // Arrange.
        using var app = _clip.OpenInApp();
        const int endMs = 10000;
        app.Page.SeekTo(endMs);
        var slider = app.Page.SeekSlider.Patterns.RangeValue.Pattern;

        // Act.
        app.Page.StepBackwardButton.Patterns.Invoke.Pattern.Invoke();

        // Assert.
        var expected = endMs - FrameMs;
        Retry.WhileFalse(
            () => Math.Abs(slider.Value.Value - expected) < 5,
            UiTiming.Timeout,
            UiTiming.PollInterval,
            throwOnTimeout: true,
            timeoutMessage: "Step back did not move to the last frame."
        );
    }

    [UiFact]
    public void AMarkAfterAKeyFrameSeekUsesTheDisplayedFrame()
    {
        // Arrange.
        using var settings = new TestSettingsFolder();
        using var folder = new TestSettingsFolder();
        var path = TestClipFixture.CreateVideoWithOneKeyFrame(folder.Path, seconds: 65, frameRate: 10);
        var options = new AppLaunchOptions { OpenFile = path };
        using var app = _clip.OpenInAppWithSettings(settings.Path, openClip: false, options);
        app.Page.WaitUntilOpened(UiTiming.Timeout);
        var playback = app.OpenSettings();
        playback.Select("PlaybackTab");
        playback.Choose("PreciseSeeking", "Always");
        app.Page.SeekTo(60000);
        var back = app.Page.StepBackwardButton.Patterns.Invoke.Pattern;
        var mark = app.Page.StartFragmentButton.Patterns.Invoke.Pattern;
        var slider = app.Page.SeekSlider.Patterns.RangeValue.Pattern;
        var forward = app.Page.StepForwardButton.Patterns.Invoke.Pattern;

        // Act.
        back.Invoke();
        mark.Invoke();
        playback.Choose("PreciseSeeking", "Auto");
        slider.SetValue(2000);
        mark.Invoke();
        forward.Invoke();

        // Assert.
        // The only key frame is at zero. The next frame is 100 ms later.
        Retry.WhileFalse(
            () => slider.Value.Value is > 95 and < 105,
            UiTiming.Timeout,
            UiTiming.PollInterval,
            throwOnTimeout: true
        );
        Assert.Equal(0, app.Page.ReadRange()?.StartMs);
    }

    [UiFact]
    public void QueuedSeekKeepsThePrecisionSelectedAtTheClick()
    {
        // Arrange.
        using var settings = new TestSettingsFolder();
        using var folder = new TestSettingsFolder();
        var path = TestClipFixture.CreateVideoWithOneKeyFrame(folder.Path, seconds: 65, frameRate: 10);
        var options = new AppLaunchOptions { OpenFile = path };
        using var app = _clip.OpenInAppWithSettings(settings.Path, openClip: false, options);
        app.Page.WaitUntilOpened(UiTiming.Timeout);
        var playback = app.OpenSettings();
        playback.Select("PlaybackTab");
        playback.Choose("PreciseSeeking", "Always");
        const int start = 60000;
        const int target = 2000;
        app.Page.SeekTo(start);
        var step = app.Page.StepBackwardButton.Patterns.Invoke.Pattern;
        var mark = app.Page.EndFragmentButton.Patterns.Invoke.Pattern;
        var slider = app.Page.SeekSlider.Patterns.RangeValue.Pattern;

        // Act.
        step.Invoke();
        mark.Invoke();
        slider.SetValue(target);
        playback.Choose("PreciseSeeking", "Auto");

        // Assert.
        Retry.WhileFalse(
            () => app.Page.ReadRange()?.StopMs < start && slider.Value.Value <= target,
            UiTiming.Timeout,
            UiTiming.PollInterval,
            throwOnTimeout: true
        );
        app.Page.StepForwardButton.Patterns.Invoke.Pattern.Invoke();
        app.Page.MarkStart(target + 100);
    }

    [UiTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ChangingTheCropOrDraftWhileAMarkIsPendingCancelsTheSave(bool changeDraft)
    {
        // Arrange.
        using var settings = new TestSettingsFolder();
        using var folder = new TestSettingsFolder();
        var path = TestClipFixture.CreateVideoWithOneKeyFrame(folder.Path, seconds: 10);
        var options = new AppLaunchOptions { OpenFile = path };
        using var app = _clip.OpenInAppWithSettings(settings.Path, openClip: false, options);
        app.Page.WaitUntilOpened(UiTiming.Timeout);
        app.Page.SeekTo(9500);
        var step = app.Page.StepBackwardButton.Patterns.Invoke.Pattern;
        var mark = app.Page.EndFragmentButton.Patterns.Invoke.Pattern;
        var crop = app.Page.CropButton.Patterns.Toggle.Pattern;
        if (!changeDraft)
        {
            crop.Toggle();
        }
        var draft = app.OpenAdvancedSave();
        draft.SelectTab("Output");

        // Act.
        step.Invoke();
        mark.Invoke();
        draft.TrySave();
        if (changeDraft)
        {
            draft.SelectVideoValue("FileTypes", "MKV");
        }
        else
        {
            crop.Toggle();
        }

        // Assert.
        var log = Path.Combine(settings.Path, "logs", "operations.log");
        Retry.WhileFalse(
            () => File.ReadAllText(log).Contains("Save cancelled") ||
                Directory.GetFiles(folder.Path).Length > 1 && app.Page.SaveButton.IsEnabled,
            UiTiming.Timeout,
            UiTiming.PollInterval,
            throwOnTimeout: true
        );
        Assert.Equal(path, Assert.Single(Directory.GetFiles(folder.Path)));
        Assert.Contains("Save cancelled", File.ReadAllText(log));
        Assert.Equal(draft.Handle, app.OpenAdvancedSave().Handle);
    }

    [UiFact]
    public void SwitchingVideosReportsTheSaveThatWaitedForAMark()
    {
        // Arrange.
        using var settings = new TestSettingsFolder();
        using var folder = new TestSettingsFolder();
        var path = TestClipFixture.CreateVideoWithOneKeyFrame(folder.Path, seconds: 10);
        File.Copy(_clip.ClipPath, Path.Combine(folder.Path, _clip.FileName));
        var options = new AppLaunchOptions { OpenFile = path };
        using var app = _clip.OpenInAppWithSettings(settings.Path, openClip: false, options);
        app.Page.WaitUntilOpened(UiTiming.Timeout);
        app.Page.SeekTo(9500);
        var backward = app.Page.StepBackwardButton.Patterns.Invoke.Pattern;
        var mark = app.Page.StartFragmentButton.Patterns.Invoke.Pattern;
        var save = app.Page.SaveButton.Patterns.Invoke.Pattern;
        var snapshot = app.Page.TakeSnapshotButton;

        // Act.
        backward.Invoke();
        mark.Invoke();
        save.Invoke();
        app.Page.SelectFile(_clip.FileName);

        // Assert.
        Assert.False(snapshot.IsEnabled);
        app.Page.WaitUntilAudioTracksLoaded(UiTiming.Timeout);
        Assert.True(snapshot.IsEnabled);
        var notice = app.Window.FindFirstDescendant(f => f.ByAutomationId("ExportNotice"));
        Assert.NotNull(notice);
        Assert.Contains("cancelled", notice.Name, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(Path.GetFileName(path), notice.Name);
        Assert.Contains("Save cancelled", File.ReadAllText(Path.Combine(settings.Path, "logs", "operations.log")));
        Assert.Empty(Directory.GetFiles(folder.Path).Except([path, Path.Combine(folder.Path, _clip.FileName)]));
        Assert.Equal(0, app.Page.ReadRange()?.StartMs);
    }

    [UiFact]
    public void TheWindowAnswersWhileAFrameStepDecodes()
    {
        // Arrange.
        using var settings = new TestSettingsFolder();
        var path = TestClipFixture.CreateVideoWithOneKeyFrame(settings.Path, seconds: 10);
        using var app = ClipChopperApp.Launch(new AppLaunchOptions { OpenFile = path });
        app.Page.WaitUntilOpened(UiTiming.Timeout);
        const int start = 9500;
        var slider = app.Page.SeekSlider.Patterns.RangeValue.Pattern;
        app.Page.SeekTo(start);
        var backward = app.Page.StepBackwardButton.Patterns.Invoke.Pattern;
        var position = slider.Value.Value;

        // Act.
        var clock = Stopwatch.StartNew();
        backward.Invoke();
        _ = app.Page.PlayButton.IsEnabled;
        var answered = clock.Elapsed;
        Retry.WhileFalse(
            () => slider.Value.Value < position,
            UiTiming.Timeout,
            TimeSpan.FromMilliseconds(5),
            throwOnTimeout: true
        );
        var stepped = clock.Elapsed;

        // Assert.
        Assert.True(answered < stepped / 2, $"The window answered after {answered}. The step took {stepped}.");
    }

    private static void WaitFor(Func<bool> condition, string message)
    {
        Retry.WhileFalse(condition, UiTiming.Timeout, UiTiming.PollInterval, throwOnTimeout: true, timeoutMessage: message);
    }
}
