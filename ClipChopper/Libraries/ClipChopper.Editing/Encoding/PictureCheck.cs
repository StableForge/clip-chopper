using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ClipChopper.Configuration;
using ClipChopper.Editing.Planning;
using FFMpegCore;

namespace ClipChopper.Editing.Encoding;

internal static class PictureCheck
{
    private const string MissingPicture = "The clip has no picture between the marks. Choose a different range.";
    private const string DecodeFirstFrame = "-fps_mode passthrough -frames:v 1 -abort_on empty_output";
    private const string ProbeSizeBytes = "32";
    private const string AutomaticThreads = "0";

    public static async Task RequireMarkedFrameAsync(ExportPlan plan, CancellationToken cancellationToken)
    {
        var request = plan.Request;
        var range = request.Range;
        int[] tracks = request.Trim == null
            ? [plan.Share!.Input.VideoIndex]
            : plan.Media.VideoStreams.Select(stream => stream.Index).Where(plan.TrimStreams.Contains).ToArray();

        // A packet can arrive before the stop mark but display after it. Compare decoded timestamps on the recording timeline.
        var filter = FormattableString.Invariant(
            $"-vf settb=AVTB,trim=start={range.Start.TotalSeconds:F7}:end={range.Stop.TotalSeconds:F7}"
        );
        foreach (var track in tracks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var check = FFMpegArguments
                .FromFileInput(request.Source, options => options
                    .WithStartTime(range.Start)
                    .WithStopTime(range.Stop)
                    .WithCustomArgument("-copyts -start_at_zero")
                )
                .OutputToNull(options => options
                    .WithCustomArgument($"-map 0:{track}")
                    .WithCustomArgument(filter)
                    .WithCustomArgument(DecodeFirstFrame)
                );
            var result = await check.ProcessAsynchronously(throwOnError: false, cancellationToken: cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (result.ExitCode == 0)
            {
                return;
            }
        }

        throw new InvalidOperationException(MissingPicture);
    }

    public static async Task RequireFrameAsync(string path, CancellationToken cancellationToken)
    {
        // A stream header or a copied packet can survive even when no picture decodes.
        using var probe = new Process();
        probe.StartInfo = new ProcessStartInfo(GlobalFFOptions.GetFFProbeBinaryPath())
        {
            ArgumentList =
            {
                "-v", "quiet", "-probesize", ProbeSizeBytes, "-threads", AutomaticThreads, "-select_streams", "v",
                "-show_entries", "frame=media_type", "-of", "default=nokey=1:noprint_wrappers=1", path,
            },
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
        };
        probe.Start();
        string? frame;
        try
        {
            frame = await probe.StandardOutput.ReadLineAsync().WaitAsync(cancellationToken);
        }
        finally
        {
            await StopAndWaitAsync(probe);
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (frame != "video")
        {
            throw new InvalidOperationException(probe.ExitCode == 0 ? MissingPicture : "FFprobe could not read the exported file.");
        }
    }

    private static async Task StopAndWaitAsync(Process probe)
    {
        try
        {
            probe.Kill();
        }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception)
        {
            // FFprobe can exit after the first frame and before Kill.
        }

        // Wait for Windows to release the file before moving or deleting it.
        if (!await Task.Run(() => probe.WaitForExit(AppConstants.EncoderCheckTimeout), CancellationToken.None))
        {
            throw new TimeoutException($"Cannot confirm that FFprobe process {probe.Id} exited.");
        }
    }
}
