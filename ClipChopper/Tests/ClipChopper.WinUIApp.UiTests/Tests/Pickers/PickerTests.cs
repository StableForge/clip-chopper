using ClipChopper.WinUIApp.UiTests.Driver;
using ClipChopper.WinUIApp.UiTests.Infrastructure;
using ClipChopper.WinUIApp.UiTests.Tests.Cases;
using Xunit;

namespace ClipChopper.WinUIApp.UiTests.Tests.Pickers;

[Collection("UI")]
public sealed class PickerTests : PickerTestsBase
{
    private const int CloseAttempts = 12;
    private readonly TestClipFixture _clip;

    public PickerTests(TestClipFixture clip)
        : base(clip)
    {
        _clip = clip;
    }

    [UiTheory]
    [ClassData(typeof(PickerCases))]
    public void OpensPicker(PickerButton picker)
    {
        AssertPickerOpensAndCancels(picker, expectElevated: false);
    }

    [UiFact]
    public void ClosingTheEditorTogetherWithAPickerDoesNotCrash()
    {
        // The result of the picker can arrive just before or just after the end of the window.
        for (var attempt = 0; attempt < CloseAttempts; attempt++)
        {
            using var settings = new TestSettingsFolder();
            using (var app = _clip.OpenInAppWithSettings(settings.Path))
            {
                app.OpenPicker(PickerButton.SaveClip);
            }

            var crash = Path.Combine(settings.Path, "crash.log");
            Assert.False(File.Exists(crash), File.Exists(crash) ? File.ReadAllText(crash) : null);
        }
    }
}
