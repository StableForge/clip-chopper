using ClipChopper.Configuration;
using ClipChopper.Domain.Media;
using ClipChopper.Domain.Selection;
using ClipChopper.Editing;
using ClipChopper.WinUIApp.UiTests.Infrastructure;
using Xunit;
using static ClipChopper.WinUIApp.UiTests.Infrastructure.ClipProbe;

namespace ClipChopper.WinUIApp.UiTests.Tests.Export;

public sealed class CopiedAudioStartTests : IDisposable
{
    private const double Tolerance = 0.05;
    private readonly ExportFixture _exports = new(VideoEncoder.X264, VideoEncoder.Vp9);

    public CopiedAudioStartTests()
    {
    }

    [Theory]
    [InlineData(".mkv", "libx264", "aac")]
    [InlineData(".webm", "libvpx-vp9", "libopus")]
    [InlineData(".mp4", "libx264", "aac")]
    [InlineData(".mov", "libx264", "aac")]
    public async Task EncodedVideoAndCopiedAudioStartAtTheMark(string suffix, string encoder, string audio)
    {
        // Arrange. The marks start seven seconds after the only earlier keyframe.
        const int start = 7;
        const int flash = 8;
        const int stop = 11;
        const int length = 12;
        var recording = _exports.MakeRecording(
            "recording.mkv",
            "-f", "lavfi", "-i", $"color=black:size=160x90:rate=30:duration={length},drawbox=color=white:t=fill:enable='between(t,{flash},{flash}.2)'",
            "-f", "lavfi", "-i", $"aevalsrc='if(between(t,{flash},{flash}.2),0.5*sin(2*PI*880*t),0)':duration={length}:sample_rate=48000",
            "-c:v", "libx264", "-preset", "ultrafast", "-g", "300", "-sc_threshold", "0", "-c:a", audio
        );
        var settings = _exports.Encode(VideoEncoder.FromName(encoder)!, VideoExtension.FromSuffix(suffix)!.Value, AudioMode.Copy);
        var range = new EncodingRange(TimeSpan.FromSeconds(start), TimeSpan.FromSeconds(stop), TimeSpan.FromSeconds(length));

        // Act.
        var result = await _exports.SaveAsync(recording, settings, range);

        // Assert.
        Assert.Null(result.Error);
        Assert.NotNull(result.SharePath);
        Assert.InRange(Duration(result.SharePath), stop - start - Tolerance, stop - start + Tolerance);
        Assert.InRange(FirstFlash(result.SharePath), flash - start - Tolerance, flash - start + Tolerance);
        Assert.InRange(FirstBeep(result.SharePath), flash - start - Tolerance, flash - start + Tolerance);
    }

    [HardwareFact]
    [Trait("Hardware", "NVENC")]
    public async Task CroppedTrimStartsAtTheMarkWithCopiedAudioAndSubtitles()
    {
        using var exports = new ExportFixture(EditorDefaults.CropEncoder);
        var subtitles = Path.Combine(exports.OutputFolder, "captions.srt");
        File.WriteAllText(subtitles, "1\n00:00:01,000 --> 00:00:02,000\nBefore\n\n2\n00:00:08,000 --> 00:00:09,000\nInside\n");
        var recording = exports.MakeRecording(
            "captions.mkv",
            "-f", "lavfi", "-i", "color=black:size=640x360:rate=30:duration=12,drawbox=color=white:t=fill:enable='between(t,8,8.2)'",
            "-f", "lavfi", "-i", "aevalsrc='if(between(t,8,8.2),0.5*sin(2*PI*880*t),0)':duration=12:sample_rate=48000",
            "-i", subtitles,
            "-c:v", "libx264", "-preset", "ultrafast", "-g", "300", "-sc_threshold", "0", "-c:a", "aac", "-c:s", "srt"
        );
        var range = new EncodingRange(TimeSpan.FromSeconds(7), TimeSpan.FromSeconds(11), TimeSpan.FromSeconds(12));

        var result = await exports.CropAsync(recording, range, new CropRegion(320, 240, 16, 24, false));

        Assert.Null(result.Error);
        Assert.NotNull(result.TrimPath);
        Assert.InRange(Duration(result.TrimPath), 4 - Tolerance, 4 + Tolerance);
        Assert.InRange(FirstFlash(result.TrimPath), 1 - Tolerance, 1 + Tolerance);
        Assert.InRange(FirstBeep(result.TrimPath), 1 - Tolerance, 1 + Tolerance);
        Assert.InRange(SingleCaptionStart(result.TrimPath), 1 - Tolerance, 1 + Tolerance);
    }

    public void Dispose() => _exports.Dispose();
}
