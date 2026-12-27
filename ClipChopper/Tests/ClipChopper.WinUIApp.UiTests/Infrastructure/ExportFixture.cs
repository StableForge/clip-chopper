using System.Diagnostics;
using ClipChopper.Configuration;
using ClipChopper.Domain;
using ClipChopper.Domain.Media;
using ClipChopper.Domain.Output;
using ClipChopper.Domain.Selection;
using ClipChopper.Editing;
using ClipChopper.Editing.Encoding;
using ClipChopper.Editing.Publication;
using ClipChopper.Logging;
using ClipChopper.WinUIApp.UiTests.Driver;
using FFMpegCore;

namespace ClipChopper.WinUIApp.UiTests.Infrastructure;

/// <summary>
/// Makes recordings with FFmpeg and exports them to a separate folder without the app.
/// </summary>
internal sealed class ExportFixture : IDisposable
{
    private readonly FFOptions _previous = GlobalFFOptions.Current;
    private readonly TestSettingsFolder _recordings = new();
    private readonly TestSettingsFolder _output = new();
    private readonly OperationLog _log = new(settingsDirectory: null);
    private readonly EncoderCheck _encoders;

    public ExportFixture(params VideoEncoder[] encoders)
    {
        var file = new SettingsFile(null);
        var defaults = new AdvancedSavePreferences(file.LoadAsUser(), file).Settings;
        Trim = defaults with
        {
            OutputFolder = SaveFolder.FromPath(OutputFolder),
            Video = defaults.Video with { Reencode = false },
        };
        GlobalFFOptions.Configure(new FFOptions { BinaryFolder = TestPaths.FFmpegDirectory });
        _encoders = new EncoderCheck(TestPaths.FFmpegDirectory, encoders.Select(encoder => encoder.Name).ToArray());
    }

    public string OutputFolder => _output.Path;

    /// <summary>
    /// Copies the streams of the recording to a trim of the same type.
    /// </summary>
    public AdvancedSaveSettings Trim { get; }

    /// <summary>
    /// Encodes only the main file.
    /// </summary>
    public AdvancedSaveSettings Encode(VideoEncoder encoder, VideoExtension container, AudioMode audio) => Trim with
    {
        Video = new VideoSettings(true, encoder) { Preset = encoder.Presets[0], BitrateKbps = 1000 },
        Audio = new AudioSelection(audio, null),
        Share = new ShareSettings(SeparateFile: false),
        ShareExtension = container,
    };

    /// <summary>
    /// Copies the video and the first audio track to the main file. The video is the first stream of the recording.
    /// </summary>
    public AdvancedSaveSettings CopyFirstAudioTrack(VideoExtension container) => Trim with
    {
        Audio = new AudioSelection(AudioMode.Selected, [1]),
        ApplyAudioWhenCopyingVideo = true,
        Share = new ShareSettings(SeparateFile: false),
        ShareExtension = container,
    };

    public string MakeRecording(string name, params string[] arguments)
    {
        var path = Path.Combine(_recordings.Path, name);
        var command = new ProcessStartInfo(TestClipFixture.FFmpegPath) { ArgumentList = { "-v", "error" } };
        foreach (var argument in arguments)
        {
            command.ArgumentList.Add(argument);
        }

        command.ArgumentList.Add(path);
        var result = MediaTool.Run(command, "test recording", UiTiming.Timeout);
        return result.ExitCode == 0 ? path : throw new InvalidOperationException(result.Error);
    }

    public Task<ExportResult> SaveAsync(string recording, AdvancedSaveSettings settings, EncodingRange range) =>
        SaveAsync(recording, settings, range, picked: null);

    public Task<ExportResult> SaveAsync(string recording, AdvancedSaveSettings settings, EncodingRange range, PickedFile? picked) =>
        SaveAsync(recording, settings, range, picked, progress: null, CancellationToken.None);

    public async Task<ExportResult> SaveAsync(
        string recording,
        AdvancedSaveSettings settings,
        EncodingRange range,
        PickedFile? picked,
        IProgress<ExportProgress>? progress,
        CancellationToken cancellationToken
    )
    {
        var export = await OpenAsync(recording, settings);
        var streams = await ReadStreamsAsync(recording);
        return await RunSafety.WaitForSaveAsync(export.SaveAsync(range, streams, null, picked, progress, cancellationToken));
    }

    public async Task<ExportResult> CropAsync(string recording, EncodingRange range, CropRegion crop)
    {
        await RunSafety.WaitForEncodersAsync(_encoders);
        var source = VideoFile.FromFile(new FileInfo(recording)) ?? throw new InvalidOperationException("Missing test video.");
        var export = new ClipExport(source, Trim, true, _encoders, _log);
        var streams = await ReadStreamsAsync(recording);
        return await RunSafety.WaitForSaveAsync(export.SaveAsync(range, streams, crop, null, null));
    }

    public async Task<ExportPreview> PreviewAsync(string recording, AdvancedSaveSettings settings, EncodingRange range)
    {
        var export = await OpenAsync(recording, settings);
        return await export.PreviewAsync(range, await ReadStreamsAsync(recording), null);
    }

    public void Dispose()
    {
        GlobalFFOptions.Configure(_previous);
        _encoders.Dispose();
        _log.Dispose();
        _recordings.Dispose();
        _output.Dispose();
    }

    private async Task<ClipExport> OpenAsync(string recording, AdvancedSaveSettings settings)
    {
        await RunSafety.WaitForEncodersAsync(_encoders);
        var source = VideoFile.FromFile(new FileInfo(recording)) ?? throw new InvalidOperationException("Missing test video.");
        return new ClipExport(source, settings, false, _encoders, _log);
    }

    // The editor lists the streams with its player. FFprobe reports the same indices.
    private static async Task<ClipStreams> ReadStreamsAsync(string recording)
    {
        var media = await FFProbe.AnalyseAsync(recording);
        int[] Indices(string type) => media.Raw.Streams.Where(stream => stream.CodecType == type).Select(stream => stream.Index).ToArray();
        return new ClipStreams(Indices("video"), Indices("audio"), Indices("subtitle"), []);
    }
}
