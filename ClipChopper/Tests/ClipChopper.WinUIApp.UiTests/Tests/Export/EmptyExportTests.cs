using System.Globalization;
using ClipChopper.Domain;
using ClipChopper.Domain.Media;
using ClipChopper.Domain.Selection;
using ClipChopper.Editing;
using ClipChopper.Editing.Publication;
using ClipChopper.WinUIApp.UiTests.Infrastructure;
using Xunit;

namespace ClipChopper.WinUIApp.UiTests.Tests.Export;

public sealed class EmptyExportTests : IDisposable
{
    private const string Previous = "Keep this export";
    private const int FramesPerSecond = 30;
    private const int StartSecond = 6;
    private const int StopSecond = 7;
    private const int RecordingSeconds = 8;
    private const int StartFrame = StartSecond * FramesPerSecond;
    private const int VideoKbps = 1000;
    private const decimal SizeLimitMb = 1m;
    private static readonly string OneSecondGop = FramesPerSecond.ToString(CultureInfo.InvariantCulture);
    private static readonly string FullLengthGop = (FramesPerSecond * RecordingSeconds).ToString(CultureInfo.InvariantCulture);
    private static readonly string ShortVideo = $"testsrc2=size=160x90:rate={FramesPerSecond}:duration=1";
    private static readonly string FullVideo = $"testsrc2=size=160x90:rate={FramesPerSecond}:duration={RecordingSeconds}";
    private static readonly string OnePictureAtStart = FullVideo + $",select='lt(t,1)+eq(n,{StartFrame})'";
    private static readonly EncodingRange Marks = new(
        TimeSpan.FromSeconds(StartSecond),
        TimeSpan.FromSeconds(StopSecond),
        TimeSpan.FromSeconds(RecordingSeconds)
    );
    private static readonly ClipStreams Streams = new([0], [1], [], []);
    private readonly TestSettingsFolder _source = new();
    private readonly TestSettingsFolder _output = new();
    private readonly AdvancedSaveSettings _trim;
    private readonly AdvancedSaveSettings _encode;
    private readonly AdvancedSaveSettings _targetSize;

    public EmptyExportTests()
    {
        var defaults = ExportPublication.Defaults();
        _trim = defaults with
        {
            Video = defaults.Video with { Reencode = false },
            Audio = AudioSelection.ForProfile(AudioMode.Copy),
            Share = new ShareSettings(SeparateFile: false),
            HistoryDirectory = _source.Path,
        };
        _encode = _trim with { Video = new VideoSettings(true, VideoEncoder.X264) { Preset = "ultrafast", BitrateKbps = VideoKbps } };
        _targetSize = _encode with { TargetMegabytes = SizeLimitMb };
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChangingTheSourceAtTheStartOfAnMkvTrimKeepsTheEarlierFile(bool rewriteInPlace)
    {
        // Arrange. The new recording has pictures only before the marks. MKV keeps those pictures.
        var source = Recording("complete.mp4", FullVideo);
        var replacement = Recording("short.mp4", ShortVideo);
        var path = Path.Combine(_output.Path, "earlier.mkv");
        File.WriteAllText(path, Previous);
        var change = new ChangeRecordingOnExport(() =>
        {
            if (rewriteInPlace)
            {
                File.Copy(replacement, source, overwrite: true);
            }
            else
            {
                File.Move(replacement, source, overwrite: true);
            }
        });

        // Act.
        var result = await ExportPublication.SaveAsync(source, _trim, Marks, Streams, new PickedFile(path), change);

        // Assert.
        Assert.Equal(ExportStage.Trimming, change.ChangedAt);
        AssertEarlierFileKept(path, result, "recording changed");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChangingTheSourceAtTheStartOfAnEncodeKeepsTheEarlierFile(bool targetSize)
    {
        // Arrange. The replacement can encode pictures from after the stop mark.
        var source = Recording("complete.mp4", FullVideo);
        var replacement = ReorderedRecording();
        var path = Path.Combine(_output.Path, "earlier.mp4");
        File.WriteAllText(path, Previous);
        var settings = targetSize ? _targetSize : _encode;
        var change = new ChangeRecordingOnExport(() => File.Move(replacement, source, overwrite: true));

        // Act.
        var result = await ExportPublication.SaveAsync(source, settings, Marks, Streams, new PickedFile(path), change);

        // Assert.
        Assert.Equal(ExportStage.Encoding, change.ChangedAt);
        AssertEarlierFileKept(path, result, "recording changed");
    }

    [Fact]
    public async Task SavingUnderANewNameLetsTheRecorderKeepWriting()
    {
        // Arrange.
        var source = Recording("active.mp4", FullVideo);
        var path = Path.Combine(_output.Path, "new.mkv");
        using var writer = File.Open(source, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        var change = new ChangeRecordingOnExport(() =>
        {
            const byte padding = 0;
            writer.WriteByte(padding);
            writer.Flush();
        });

        // Act.
        var result = await ExportPublication.SaveAsync(source, _trim, Marks, Streams, new PickedFile(path), change);

        // Assert.
        Assert.Equal(ExportStage.Trimming, change.ChangedAt);
        Assert.Null(result.Error);
        Assert.Equal(path, result.TrimPath);
        Assert.True(ClipProbe.DecodedFrames(path, 0) > 0);
    }

    [Theory]
    [InlineData(".mp4", "0")]
    [InlineData(".mkv", "10")]
    public async Task TrimAfterTheLastPictureKeepsTheEarlierFile(string extension, string offset)
    {
        // Arrange.
        var source = Recording("source.mp4", ShortVideo, "-output_ts_offset", offset);

        // Act & Assert.
        await AssertKeptAsync(source, _trim, extension);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EncodeWithOnlySoundKeepsTheEarlierFile(bool targetSize)
    {
        // Arrange. MKV can keep a video stream header even when the encoder wrote no frames.
        var source = Recording("source.mp4", ShortVideo);
        var settings = targetSize ? _targetSize : _encode;

        // Act & Assert.
        await AssertKeptAsync(source, settings, ".mkv");
    }

    [Theory]
    [InlineData(".mp4")]
    [InlineData(".mkv")]
    public async Task UnknownVideoDurationCannotHideAnEmptyTrim(string extension)
    {
        // Arrange.
        var source = Recording("live.mkv", ShortVideo, "-live", "1");

        // Act & Assert.
        await AssertKeptAsync(source, _trim, extension);
    }

    [Theory]
    [InlineData(false, ".mp4")]
    [InlineData(true, ".mp4")]
    [InlineData(false, ".mkv")]
    public async Task FramesBeforeAGapCannotReplaceTheEarlierFile(bool selectAudio, string extension)
    {
        // Arrange.
        var source = Recording("gap.mp4", FullVideo + $",select='lt(t,1)+gte(t,{StopSecond})'", "-fps_mode", "passthrough");
        var settings = selectAudio
            ? _trim with { Audio = new AudioSelection(AudioMode.Selected, [1]), ApplyAudioWhenCopyingVideo = true }
            : _trim;

        // Act & Assert.
        await AssertKeptAsync(source, settings, extension);
    }

    [Fact]
    public async Task UndecodableKeyframeKeepsTheEarlierFile()
    {
        // Arrange. Damage the first slice of the keyframe at the start mark.
        var source = Recording("damaged.mp4", FullVideo, "-g", OneSecondGop);
        DamagePacket(source, StartFrame);

        // Act & Assert.
        await AssertKeptAsync(source, _trim, ".mp4");
    }

    [Theory]
    [InlineData(".mkv")]
    [InlineData(".mp4")]
    public async Task ReorderedFramesAfterTheStopMarkCannotReplaceTheEarlierFile(string extension)
    {
        // Arrange. FFmpeg reads packets for the pictures at 7.5 seconds before the last picture at one second.
        var source = ReorderedRecording();

        // Act & Assert.
        await AssertKeptAsync(source, _trim, extension);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EncodingPicturesAfterTheStopMarkKeepsTheEarlierFile(bool targetSize)
    {
        // Arrange.
        var source = ReorderedRecording();
        var settings = targetSize ? _targetSize : _encode;

        // Act & Assert.
        await AssertKeptAsync(source, settings, ".mp4");
    }

    [Fact]
    public async Task EarlierPicturesCannotHideDamageToTheOnlyPictureBetweenTheMarks()
    {
        // Arrange. The first picture after the opening second is at the start mark.
        var source = Recording("damaged.mp4", OnePictureAtStart, "-fps_mode", "passthrough");
        DamagePacket(source, FramesPerSecond);

        // Act & Assert.
        await AssertKeptAsync(source, _trim, ".mkv");
    }

    [Fact]
    public async Task FrameRateConversionThatDropsTheOnlyPictureKeepsTheEarlierFile()
    {
        // Arrange. The picture at six seconds lasts less than half an output frame.
        var source = Recording("one.mp4", OnePictureAtStart, "-fps_mode", "passthrough");
        var settings = _encode with { Video = _encode.Video with { FrameRate = 1 } };

        // Act & Assert.
        await AssertKeptAsync(source, settings, ".mp4");
    }

    [Fact]
    public async Task OneDecodablePictureAtTheStartMarkCanReplaceTheEarlierFile()
    {
        // Arrange.
        var source = Recording("one.mp4", OnePictureAtStart, "-fps_mode", "passthrough");
        var path = Path.Combine(_output.Path, "earlier.mkv");
        File.WriteAllText(path, Previous);

        // Act.
        var result = await ExportPublication.SaveAsync(source, _trim, Marks, Streams, new PickedFile(path));

        // Assert.
        Assert.Null(result.Error);
        Assert.Equal(path, result.TrimPath);
        Assert.Equal(FramesPerSecond + 1, ClipProbe.DecodedFrames(path, 0));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InterruptedRecordingKeepsTheEarlierFile(bool reencode)
    {
        // Arrange. The index survives but the packets between the marks are missing.
        var source = Recording("interrupted.mp4", FullVideo, "-movflags", "+faststart", "-g", OneSecondGop);
        using (var file = File.OpenWrite(source))
        {
            file.SetLength(file.Length / 2);
        }

        // Act & Assert.
        await AssertKeptAsync(source, reencode ? _encode : _trim, ".mp4");
    }

    [Theory]
    [InlineData(false, ".mp4")]
    [InlineData(false, ".mkv")]
    [InlineData(true, ".mkv")]
    public async Task ACompleteRecordingCanReplaceTheEarlierFile(bool targetSize, string extension)
    {
        // Arrange.
        var source = Recording("complete.mp4", FullVideo, "-g", FullLengthGop);
        var path = Path.Combine(_output.Path, "earlier" + extension);
        File.WriteAllText(path, Previous);
        var settings = targetSize ? _targetSize : _trim;

        // Act.
        var result = await ExportPublication.SaveAsync(source, settings, Marks, Streams, new PickedFile(path));

        // Assert.
        Assert.Null(result.Error);
        Assert.Equal(path, result.TrimPath ?? result.SharePath);
        Assert.Equal(targetSize, result.TargetSize != null);
        Assert.Equal(path, Assert.Single(SavedOutput.Read(_source.Path)).Output);
        Assert.True(ClipProbe.DecodedFrames(path, 0) > 0);
    }

    [Fact]
    public async Task ASecondTrackWithOneSmallPictureCanReplaceTheEarlierFile()
    {
        // Arrange. Only the second video track reaches the marks.
        var source = TestClipFixture.CreateRecording(
            _source.Path,
            "tracks.mkv",
            [
                "-f", "lavfi", "-i", ShortVideo,
                "-f", "lavfi", "-i", $"color=size=160x90:rate=1:duration={RecordingSeconds}",
                "-map", "0", "-map", "1", "-c:v", "libx264", "-preset", "ultrafast", "-g", "1",
                "-disposition:v:0", "0", "-disposition:v:1", "default",
            ]
        );
        var path = Path.Combine(_output.Path, "earlier.mp4");
        File.WriteAllText(path, Previous);
        var streams = new ClipStreams([0, 1], [], [], []);

        // Act.
        var result = await ExportPublication.SaveAsync(source, _trim, Marks, streams, new PickedFile(path));

        // Assert.
        Assert.Null(result.Error);
        Assert.Equal(path, result.TrimPath);
        Assert.Equal(1, ClipProbe.DecodedFrames(path, 1));
    }

    public void Dispose()
    {
        _source.Dispose();
        _output.Dispose();
    }

    #region Helper Methods

    private string ReorderedRecording()
    {
        const string bFrames = "3";
        var video = FullVideo + $",select='lt(t,1)+gte(t,{StopSecond}.5)'";
        return Recording("gap.mp4", video, "-bf", bFrames, "-fps_mode", "passthrough");
    }

    private static void DamagePacket(string source, int index)
    {
        const int sliceDataOffset = 5;
        const int damagedBytes = 16;
        var position = ClipProbe.VideoPacketPosition(source, index);
        using var file = File.OpenWrite(source);
        file.Position = position + sliceDataOffset;
        file.Write(new byte[damagedBytes]);
    }

    private string Recording(string name, string video, params string[] options)
    {
        return TestClipFixture.CreateRecording(
            _source.Path,
            name,
            [
                "-f", "lavfi", "-i", video,
                "-f", "lavfi", "-i", $"sine=duration={RecordingSeconds}",
                "-c:v", "libx264", "-preset", "ultrafast", "-c:a", "aac", .. options,
            ]
        );
    }

    private async Task AssertKeptAsync(string source, AdvancedSaveSettings settings, string extension)
    {
        var path = Path.Combine(_output.Path, "earlier" + extension);
        File.WriteAllText(path, Previous);

        var result = await ExportPublication.SaveAsync(source, settings, Marks, Streams, new PickedFile(path));

        AssertEarlierFileKept(path, result, "picture");
    }

    private void AssertEarlierFileKept(string path, ExportResult result, string error)
    {
        Assert.Equal(Previous, File.ReadAllText(path));
        Assert.Contains(error, result.Error);
        Assert.Null(result.TrimPath);
        Assert.Null(result.SharePath);
        Assert.Null(result.TargetSize);
        Assert.False(File.Exists(SavedOutput.HistoryPath(_source.Path)));
        Assert.Equal(path, Assert.Single(Directory.GetFiles(_output.Path)));
    }

    #endregion
}
