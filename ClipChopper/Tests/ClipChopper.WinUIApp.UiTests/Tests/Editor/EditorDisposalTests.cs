using ClipChopper.Configuration;
using ClipChopper.WinUIApp.UiTests.Driver;
using ClipChopper.WinUIApp.UiTests.Infrastructure;
using FlaUI.Core.Tools;
using Xunit;

namespace ClipChopper.WinUIApp.UiTests.Tests.Editor;

[Collection("UI")]
public sealed class EditorDisposalTests
{
    private readonly TestClipFixture _clip;

    public EditorDisposalTests(TestClipFixture clip)
    {
        _clip = clip;
    }

    [UiFact]
    public void ClosesCleanlyDuringPlaybackAfterFolderRefreshes()
    {
        // Arrange.
        using var settings = new TestSettingsFolder();
        using var app = _clip.OpenInAppWithSettings(settings.Path);
        var refresh = app.Page.RefreshButton.Patterns.Invoke.Pattern;
        var time = app.Page.CurrentTimeText;
        var initial = time.Name;
        app.Page.PlayButton.Patterns.Invoke.Pattern.Invoke();
        Retry.WhileFalse(() => time.Name != initial, UiTiming.Timeout, UiTiming.PollInterval, throwOnTimeout: true);

        // Act.
        for (var i = 0; i < 4; i++)
        {
            refresh.Invoke();
        }
        var afterRefresh = time.Name;
        Retry.WhileFalse(() => time.Name != afterRefresh, UiTiming.Timeout, UiTiming.PollInterval, throwOnTimeout: true);

        // Assert.
        Assert.True(app.CloseMainWindow());
    }

    [UiFact]
    public void DisposalLetsTheEditorSaveItsWindowBeforeExit()
    {
        using var settings = new TestSettingsFolder();
        using (var app = _clip.OpenInAppWithSettings(settings.Path, openClip: false))
        {
            Assert.False(app.HasExited);
            Assert.False(File.Exists(settings.FilePath));
        }

        Assert.NotNull(new SettingsFile(settings.Path).LoadAsUser().WindowSettings);
    }
}
