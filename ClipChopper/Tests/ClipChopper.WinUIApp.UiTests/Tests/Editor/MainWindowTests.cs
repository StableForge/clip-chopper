using System.Diagnostics;
using System.Text.Json;
using ClipChopper.Configuration;
using ClipChopper.WinUIApp.UiTests.Driver;
using ClipChopper.WinUIApp.UiTests.Infrastructure;
using ClipChopper.WinUIApp.UiTests.Tests.Cases;
using FlaUI.Core.Tools;
using Xunit;
using static ClipChopper.WinUIApp.UiTests.Infrastructure.TestClipFixture;

namespace ClipChopper.WinUIApp.UiTests.Tests.Editor;

[Collection("UI")]
public sealed class MainWindowTests
{
    private static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(3);

    private readonly TestClipFixture _clip;

    public MainWindowTests(TestClipFixture clip)
    {
        _clip = clip;
    }

    [UiFact]
    public void OpensFileFromLaunchArgument()
    {
        using var settings = new TestSettingsFolder();
        SavePreviousFolder(settings);
        MainWindowState state;
        using (var app = _clip.OpenInAppWithSettings(settings.Path))
        {
            app.Page.WaitUntilAudioTracksLoaded(UiTiming.Timeout);
            state = app.Page.ReadState();
            app.Capture("opened").Dispose();
            var track = Assert.Single(app.Page.AudioTrackSelector.Patterns.Selection.Pattern.Selection.Value);
            Assert.Equal("Audio Track 1", track.Name);
        }

        Assert.True(state.IsOpened, "VideoOpened: the play button is enabled.");
        Assert.Equal(AppConstants.ProductName, state.Title);
        Assert.Equal("00:10.000", state.Duration);
        Assert.InRange(state.SeekMaximum, 9900, 10100);
        Assert.Equal("00:00.000", state.CurrentTime);
        Assert.Equal(_clip.FileName, state.SelectedFileName);
        Assert.True(state.IsAudioSelectorEnabled, "AudioTrackFound: the audio selector is enabled.");
        Assert.False(state.IsCropOn, "CropOff: the crop button is off.");
        Assert.NotNull(state.Fragment);
        Assert.Equal(0, state.Fragment.StartMs);
        Assert.InRange(state.Fragment.StopMs, state.SeekMaximum - 1, state.SeekMaximum + 1);
        using var saved = JsonDocument.Parse(File.ReadAllText(settings.FilePath));
        var files = saved.RootElement.GetProperty(nameof(UserSettings)).GetProperty(nameof(UserSettings.Files));
        Assert.Equal(settings.Path, files.GetProperty(nameof(FilesSettings.PreviousPath)).GetString());
    }

    [UiFact]
    public void StartsWhenThePreviousFolderCannotBeListed()
    {
        using var settings = new TestSettingsFolder();
        using var folder = new UnreadableFolder();
        Assert.True(Directory.Exists(folder.Path));
        Assert.Throws<UnauthorizedAccessException>(() => Directory.GetFiles(folder.Path));
        Assert.True(new SettingsFile(settings.Path).TrySavePreviousPath(folder.Path));

        using var app = _clip.OpenInAppWithSettings(settings.Path, openClip: false);

        app.Page.WaitForFileOrder();
        Assert.True(app.CloseMainWindow());
    }

    [UiFact]
    public void SelectingAStaleEntryClearsTheListAfterTheFolderIsRenamed()
    {
        using var settings = new TestSettingsFolder();
        const string clip = "clip.mp4";
        var folder = CreateFolderWithClip(settings, clip);
        using var app = _clip.OpenInAppWithSettings(settings.Path, openClip: false);
        app.Page.WaitForFileOrder(clip);
        folder.MoveTo(Path.Combine(settings.Path, "renamed"));

        app.Page.SelectFile(clip);
        app.Page.DismissMissingFileMessage();

        app.Page.WaitForFileOrder();
        Assert.True(app.CloseMainWindow());
    }

    [UiFact]
    public void RefreshClearsTheListAfterTheFolderIsRenamed()
    {
        using var settings = new TestSettingsFolder();
        const string clip = "clip.mp4";
        var folder = CreateFolderWithClip(settings, clip);
        var original = folder.FullName;
        using var app = _clip.OpenInAppWithSettings(settings.Path, openClip: false);
        app.Page.WaitForFileOrder(clip);

        folder.MoveTo(Path.Combine(settings.Path, "renamed"));
        app.Page.RefreshButton.Patterns.Invoke.Pattern.Invoke();

        app.Page.WaitForFileOrder();
        folder.MoveTo(original);
        app.Page.RefreshButton.Patterns.Invoke.Pattern.Invoke();
        app.Page.WaitForFileOrder(clip);
    }

    [UiTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReopensTheOnlyFileAfterTheRecordingFinishes(bool refresh)
    {
        const string name = "capture.mp4";
        using var settings = new TestSettingsFolder();
        using var media = new TestSettingsFolder();
        var recording = Path.Combine(media.Path, name);
        var data = File.ReadAllBytes(_clip.ClipPath);
        File.WriteAllBytes(recording, data[..(data.Length / 2)]);
        var options = new AppLaunchOptions { OpenFile = recording };
        using var app = _clip.OpenInAppWithSettings(settings.Path, openClip: false, options: options);
        var log = Path.Combine(settings.Path, "logs", "operations.log");
        Retry.WhileFalse(
            () => File.Exists(log) && File.ReadAllText(log).Contains("FileOpen failed reason=Player"),
            UiTiming.Timeout,
            UiTiming.PollInterval,
            throwOnTimeout: true
        );
        Assert.False(app.Page.PlayButton.IsEnabled);

        File.WriteAllBytes(recording, data);
        if (refresh)
        {
            app.Page.RefreshButton.Patterns.Invoke.Pattern.Invoke();
        }
        else
        {
            app.Page.SelectFile(name);
        }

        app.Page.WaitUntilOpened(UiTiming.Timeout);
        var state = app.Page.ReadState();
        Assert.Equal(name, state.SelectedFileName);
        Assert.Equal("00:10.000", state.Duration);
    }

    [UiFact]
    public void BrowsingAnotherFolderKeepsMarksWhenTheSourceFolderIsUnavailable()
    {
        using var settings = new TestSettingsFolder();
        using var other = new TestSettingsFolder();
        const string otherFile = "other.mp4";
        File.WriteAllBytes(Path.Combine(other.Path, otherFile), [1]);
        var link = Path.Combine(settings.Path, "videos");
        var target = Path.GetDirectoryName(_clip.ClipPath)!;
        var command = new ProcessStartInfo("cmd.exe") { ArgumentList = { "/c", "mklink", "/J", link, target } };
        var result = MediaTool.Run(command, "folder link", UiTiming.Timeout);
        Assert.True(result.ExitCode == 0, result.Error);
        var options = new AppLaunchOptions { OpenFile = Path.Combine(link, _clip.FileName) };
        using var app = _clip.OpenInAppWithSettings(settings.Path, openClip: false, options: options);
        app.Page.WaitUntilOpened(UiTiming.Timeout);
        app.Page.MarkRange(StartMs, EndMs);
        var marked = app.Page.ReadRange();
        Assert.NotNull(marked);

        Directory.Delete(link);
        app.OpenPicker(PickerButton.OpenFolder).SelectFolder(other.Path);
        app.Page.WaitForFileOrder(otherFile);

        Assert.Equal(marked, app.Page.ReadRange());
    }

    [UiFact]
    public void RestoresThePreviousFolderAndSizeOrderAfterRestart()
    {
        using var settings = new TestSettingsFolder();
        SavePreviousFolder(settings);
        const string middle = "a.mp4";
        const string largest = "b.mp4";
        const string smallest = "c.mp4";
        File.WriteAllBytes(Path.Combine(settings.Path, middle), [1, 2]);
        File.WriteAllBytes(Path.Combine(settings.Path, largest), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(settings.Path, smallest), [1]);

        using (var app = _clip.OpenInAppWithSettings(settings.Path, openClip: false))
        {
            app.Page.WaitForFileOrder(middle, largest, smallest);
            app.SelectSortOption("Size");
            app.Page.WaitForFileOrder(smallest, middle, largest);
            app.SelectSortOption("Descending");
            app.Page.WaitForFileOrder(largest, middle, smallest);
            Assert.True(app.CloseMainWindow());
        }

        using var restarted = _clip.OpenInAppWithSettings(settings.Path, openClip: false);
        restarted.Page.WaitForFileOrder(largest, middle, smallest);
    }

    [UiTheory]
    [ClassData(typeof(RangeEdgeCases))]
    public void InvokesMarkAsSoonAsPlayable(RangeEdge edge)
    {
        using var app = _clip.LaunchWithClip();
        app.Page.WaitUntilPlayable(UiTiming.Timeout);
        var button = edge == RangeEdge.Start ? app.Page.StartFragmentButton : app.Page.EndFragmentButton;
        button.Patterns.Invoke.Pattern.Invoke();

        app.Page.WaitUntilOpened(UiTiming.Timeout);
        Assert.False(app.HasExited);
        Assert.NotNull(app.Page.ReadRange());
    }

    [UiFact]
    public void PlaybackClockAndSliderShowThePositionUsedForTheStartMark()
    {
        // Arrange.
        using var app = _clip.OpenInApp();
        var page = app.Page;
        var slider = page.SeekSlider.Patterns.RangeValue.Pattern;
        var mark = page.StartFragmentButton.Patterns.Invoke.Pattern;

        // Act.
        page.PlayButton.Patterns.Invoke.Pattern.Invoke();
        Retry.WhileFalse(() => slider.Value.Value >= 250, UiTiming.Timeout, UiTiming.PollInterval, throwOnTimeout: true);
        var shown = page.ReadPosition();
        var position = slider.Value.Value;
        mark.Invoke();
        Retry.WhileFalse(() => page.ReadRange()?.StartMs > 0, UiTiming.Timeout, UiTiming.PollInterval, throwOnTimeout: true);

        // Assert.
        Assert.NotNull(shown);
        Assert.InRange(position, 250, 999);
        var range = page.ReadRange();
        Assert.NotNull(range);
        const int tolerance = MainWindowPage.FrameToleranceMs * 3;
        Assert.InRange(Math.Abs(range.StartMs - shown.Value.TotalMilliseconds), 0, tolerance);
        Assert.InRange(Math.Abs(range.StartMs - position), 0, tolerance);
    }

    [UiFact]
    public void MarksStartAndEnd()
    {
        using var app = _clip.OpenInApp();

        app.Page.SeekTo(StartMs);
        Assert.Equal("00:02.000", app.Page.ReadState().CurrentTime);

        app.Page.MarkStart(StartMs);
        var afterStart = app.Page.ReadState();
        Assert.NotNull(afterStart.Fragment);
        Assert.InRange(afterStart.Fragment.StartMs, StartMs - MainWindowPage.FrameToleranceMs, StartMs + MainWindowPage.FrameToleranceMs);
        Assert.InRange(afterStart.Fragment.StopMs, afterStart.SeekMaximum - 1, afterStart.SeekMaximum + 1);

        app.Page.SeekTo(EndMs);
        app.Page.MarkEnd(EndMs);
        var afterEnd = app.Page.ReadState();
        Assert.NotNull(afterEnd.Fragment);
        Assert.InRange(afterEnd.Fragment.StopMs, EndMs - MainWindowPage.FrameToleranceMs, EndMs + MainWindowPage.FrameToleranceMs);
        Assert.InRange(afterEnd.Fragment.StartMs, StartMs - MainWindowPage.FrameToleranceMs, StartMs + MainWindowPage.FrameToleranceMs);
        Assert.InRange(afterEnd.SeekValue, EndMs - MainWindowPage.FrameToleranceMs, EndMs + MainWindowPage.FrameToleranceMs);

        app.Capture("marked").Dispose();
    }

    [UiFact]
    public void IgnoresLaunchFileWithUnsupportedExtension()
    {
        var unsupportedPath = _clip.CopyClipAs("unsupported-clip.avi");
        bool hasExited;
        MainWindowState state;
        using (var app = ClipChopperApp.Launch(new AppLaunchOptions { OpenFile = unsupportedPath }))
        {
            Thread.Sleep(SettleTime);
            hasExited = app.HasExited;
            state = app.Page.ReadState();
        }

        Assert.False(hasExited, "AppRunning: the app must keep running after --open with an unsupported file.");
        Assert.False(state.IsOpened, "NoVideoOpened: the play button is disabled.");
        Assert.Null(state.SelectedFileName);
        Assert.Null(state.Fragment);
    }

    [UiFact]
    public void KeepsRangeStatusOffWithoutExposeRangeOption()
    {
        MarkedRange? range;
        using (var app = _clip.OpenInApp(new AppLaunchOptions { ExposeRange = false }))
        {
            app.Page.SeekTo(StartMs);
            app.Page.StartFragmentButton.Patterns.Invoke.Pattern.Invoke();
            Thread.Sleep(SettleTime);
            range = app.Page.ReadRange();
        }

        Assert.Null(range);
    }

    private static DirectoryInfo CreateFolderWithClip(TestSettingsFolder settings, string clip)
    {
        var folder = Directory.CreateDirectory(Path.Combine(settings.Path, "original"));
        File.WriteAllBytes(Path.Combine(folder.FullName, clip), [1]);
        Assert.True(new SettingsFile(settings.Path).TrySavePreviousPath(folder.FullName));
        return folder;
    }

    private static void SavePreviousFolder(TestSettingsFolder settings)
    {
        var json = JsonSerializer.Serialize(new { UserSettings = new { Files = new { PreviousPath = settings.Path } } });
        File.WriteAllText(settings.FilePath, json);
    }
}
