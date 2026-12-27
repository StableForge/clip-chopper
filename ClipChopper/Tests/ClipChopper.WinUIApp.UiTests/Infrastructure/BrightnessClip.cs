using System.Diagnostics;
using ClipChopper.WinUIApp.UiTests.Driver;

namespace ClipChopper.WinUIApp.UiTests.Infrastructure;

/// <summary>
/// A clip that gets brighter at a steady rate, so the picture tells the time of a frame.
/// </summary>
internal sealed class BrightnessClip : IDisposable
{
    private const int FirstLevel = 100;
    private const int LevelsPerSecond = 10;
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory(TestClipFixture.FolderPrefix);

    public BrightnessClip(int seconds, bool withAudio)
    {
        Path = System.IO.Path.Combine(_folder.FullName, "brightness.mp4");
        var source = FormattableString.Invariant($"color=black:size=320x180:rate=30:duration={seconds},format=yuv420p,geq=lum='{FirstLevel}+{LevelsPerSecond}*T':cb=128:cr=128");
        var command = new ProcessStartInfo(TestClipFixture.FFmpegPath);
        string[] audio = withAudio
            ? ["-f", "lavfi", "-i", FormattableString.Invariant($"sine=duration={seconds}"), "-c:a", "aac"]
            : [];
        string[] arguments =
        [
            "-v", "error", "-f", "lavfi", "-i", source,
            .. audio,
            "-c:v", "libx264", "-g", "30", Path,
        ];
        foreach (var argument in arguments)
        {
            command.ArgumentList.Add(argument);
        }
        var result = MediaTool.Run(command, "brightness test clip", UiTiming.Timeout);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException(result.Error);
        }
    }

    public string Path { get; }

    public static double ReadSeconds(double brightness)
    {
        // The player expands the limited video range to the full range of the picture.
        var level = 16 + (brightness * 219 / 255);
        return (level - FirstLevel) / LevelsPerSecond;
    }

    public void Dispose() => _folder.Delete(recursive: true);
}
