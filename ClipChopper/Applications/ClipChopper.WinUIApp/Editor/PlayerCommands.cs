using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ClipChopper.Editing.Playback;
using FlyleafLib.MediaFramework.MediaFrame;
using FlyleafLib.MediaPlayer;

namespace ClipChopper.WinUIApp.Editor;

/// <summary>
/// The window queues commands in click order. Only the slow player calls run on worker threads.
/// </summary>
internal sealed class PlayerCommands(Player player, Action<Exception> reportError)
{
    private static readonly TimeSpan SeekTimeout = TimeSpan.FromSeconds(5);
    private SeekPosition? _position;
    private Task _last = Task.CompletedTask;
    private FrameSteps? _steps;
    private PendingSeek? _seek;
    private int _marks;
    private int _refusedMarks;
    private PendingSeek? _replay;
    private Task? _playCommand;
    private int _version;

    public void Select(string? path)
    {
        Stop();
        if (path == null)
        {
            Run(player.Stop);
        }
        else
        {
            // Flyleaf can cancel an unfinished open when the next file arrives.
            Run(() => player.OpenAsync(path));
        }
    }

    public void Stop()
    {
        Interlocked.Increment(ref _version);
        _position = null;
        _steps = null;
        _seek?.Dispose();
        _seek = null;
        CancelReplay();
        _playCommand = null;
    }

    public void Seek(Action seek, long? position)
    {
        // A mark or another command between the steps and the slider already ended the batch.
        if (position != null)
        {
            _steps?.Cancel();
        }

        // A relative jump or a command queued after Play still needs the first picture.
        if (position == null || _last != _playCommand)
        {
            _replay = null;
        }
        else
        {
            CancelReplay();
        }
        // Shift can be released while a frame step is still decoding.
        var accurate = player.Config.Playback.SeekAccurate;
        // A relative jump needs the current frame. Slider positions replace one another.
        RunOnWindow(() => StartSeek(seek, position, accurate), waitForSeek: position == null);
    }

    private void StartSeek(Action seek, long? position, bool accurate)
    {
        if (!player.CanPlay)
        {
            return;
        }

        var previous = player.Config.Playback.SeekAccurate;
        var start = player.CurTime;
        var pending = new PendingSeek(player, position);
        try
        {
            var atEnd = position > 0 && position / TimeSpan.TicksPerMillisecond == player.Duration / TimeSpan.TicksPerMillisecond;
            player.Config.Playback.SeekAccurate = accurate || atEnd;
            seek();
            // A relative jump past the end does nothing and sends no completion event.
            if (position == null && player.CurTime == start)
            {
                return;
            }
            _seek?.Dispose();
            _position = new SeekPosition(player.CurTime, pending.Completion);
            _seek = pending;
            if (position != null)
            {
                // The new position no longer depends on the commands that the timeout dropped.
                _refusedMarks = 0;
            }
        }
        finally
        {
            player.Config.Playback.SeekAccurate = previous;
            if (_seek != pending)
            {
                pending.Dispose();
            }
        }
    }

    public void TogglePlayback()
    {
        if (_replay != null)
        {
            // Cancel autoplay only. A mark still needs confirmation of the first frame.
            _replay = null;
            return;
        }

        _playCommand = Enqueue(TogglePlaybackAsync);
    }

    private void CancelReplay()
    {
        _replay?.Dispose();
        _replay = null;
    }

    private async Task TogglePlaybackAsync(int version)
    {
        var atEnd = player.Status == Status.Paused && player.Duration > 0 && MarkTime() >= player.Duration;
        if (player.Status != Status.Ended && !atEnd)
        {
            await RunOnWorkerAsync(version, player.TogglePlayPause);
            return;
        }

        // Flyleaf ignores Play until the seek leaves the ended state.
        StartSeek(() => player.Seek(0), 0, accurate: true);
        if (_seek is not { } replay || _position == null)
        {
            return;
        }

        _replay = replay;
        try
        {
            if (!await FinishSeekAsync(replay, _position, version, requirePicture: true) || _replay != replay ||
                player.Status != Status.Paused)
            {
                return;
            }
        }
        finally
        {
            _replay = null;
        }
        await RunOnWorkerAsync(version, player.Play);
    }

    public void PlayAudioTrack(int index) => Run(() =>
    {
        // Opening the default track again also decodes the current picture again.
        if (player.Audio.Streams.ElementAtOrDefault(index) is { Enabled: false } track)
        {
            player.Open(track);
        }
    });

    public void StepFrames(int count)
    {
        if (_steps?.TryAdd(count) == true)
        {
            return;
        }

        var steps = new FrameSteps(count, _steps);
        Enqueue(async version =>
        {
            var before = player.CurTime;
            await RunOnWorkerAsync(version, () => ShowFrames(steps, version));
            if (IsCurrent(version) && player.CurTime != before)
            {
                // Returning to this frame later must not restore the slider maximum.
                _seek?.Dispose();
                _seek = null;
                _position = null;
            }
        });
        _steps = steps;
    }

    public async Task<bool> MarkAsync(Func<long, bool> mark, Task<bool> previous)
    {
        bool? accepted = null;
        var number = ++_marks;
        var current = await RunOnWindow(() =>
        {
            if (number > _refusedMarks && MarkTime() is { } time)
            {
                accepted = mark(time);
            }
        });

        // An impossible boundary leaves the previous mark unchanged, including any earlier failure.
        return current && accepted.HasValue && (accepted.Value || await previous);
    }

    private long? MarkTime()
    {
        var time = player.CurTime;
        return _position == null ? time : _position.MarkTime(time, player.Duration);
    }

    private bool IsCurrent(int version) => version == Volatile.Read(ref _version);

    private void ShowFrames(FrameSteps batch, int version)
    {
        var steps = batch.Take();
        if (!player.Video.IsOpened || player.VideoDecoder == null)
        {
            return;
        }

        for (; steps > 0 && !batch.Cancelled && IsCurrent(version); steps--)
        {
            player.ShowFrameNext();
        }

        // A nominal frame rate cannot tell us where the previous pictures start.
        for (; steps < 0 && player.CurTime > 0 && !batch.Cancelled && IsCurrent(version); steps++)
        {
            ShowPreviousFrame(batch, version);
        }

        // A step pauses playback even when the slider replaces its destination.
        if (batch.Cancelled && IsCurrent(version) && player.IsPlaying)
        {
            player.Pause();
        }
    }

    private void ShowPreviousFrame(FrameSteps batch, int version)
    {
        var start = player.CurTime;
        player.ShowFramePrev();
        // Flyleaf leaves playback in reverse after ShowFramePrev.
        player.ReversePlayback = false;

        bool Active() => !batch.Cancelled && IsCurrent(version);
        if (!Active())
        {
            return;
        }

        // Two pictures can share one nominal frame number. Decode up to the original time.
        var decoder = player.VideoDecoder;
        var previous = player.CurTime;
        if (previous >= start)
        {
            // Flyleaf can return the same picture for an empty slot. Never seek before
            // the first known key frame, where the decoder can retry indefinitely.
            var keyFrame = decoder.StartTime;
            if (keyFrame == long.MinValue || keyFrame >= start)
            {
                return;
            }

            var first = decoder.GetFrameNumber(keyFrame);
            var last = decoder.GetFrameNumber(start);
            // Try the adjacent slot, then scan from the known key frame even for a long gap.
            for (var number = Math.Max(first, last - 2); Active(); number = first)
            {
                var found = TakeTime(decoder.GetFrame(number));
                if (found is { } time && time < start)
                {
                    previous = time;
                    break;
                }
                if (number == first)
                {
                    return;
                }
            }
        }

        // Start again from the known earlier picture. The target can share a frame
        // number with a later key frame, so seeking to its number may overshoot.
        var anchor = decoder.GetFrameNumber(previous);
        if (anchor == decoder.GetFrameNumber(start) && decoder.StartTime != long.MinValue)
        {
            // Leave room for a forward step to reset Flyleaf after going backwards.
            anchor = Math.Max(decoder.GetFrameNumber(decoder.StartTime), anchor - 2);
        }
        while (Active() && TakeTime(decoder.GetFrameNext2()) is { } next && next < start && next > previous)
        {
            previous = next;
        }
        if (!Active())
        {
            return;
        }

        // Restore the decoder position so Play continues at the following picture.
        player.ShowFrame(anchor);
        for (var shown = -1L; Active() && shown < player.CurTime && player.CurTime < previous;)
        {
            shown = player.CurTime;
            player.ShowFrameNext();
        }
    }

    private static long? TakeTime(VideoFrame? frame)
    {
        var time = frame?.Timestamp;
        frame?.Dispose();
        return time;
    }

    private void Run(Action command) => Enqueue(version => RunOnWorkerAsync(version, command));

    private Task RunOnWorkerAsync(int version, Action command) => Task.Run(() =>
    {
        if (IsCurrent(version))
        {
            command();
        }
    });

    private Task<bool> RunOnWindow(Action command, bool waitForSeek = true)
    {
        return Enqueue(
            _ =>
            {
                command();
                return Task.CompletedTask;
            },
            waitForSeek
        );
    }

    private Task<bool> Enqueue(Func<int, Task> command, bool waitForSeek = true)
    {
        _steps = null;
        var next = RunAfterAsync(_last, _version, command, waitForSeek);
        _last = next;
        return next;
    }

    private async Task<bool> RunAfterAsync(Task previous, int version, Func<int, Task> command, bool waitForSeek)
    {
        await previous;
        if (!IsCurrent(version))
        {
            return false;
        }

        try
        {
            // Let Flyleaf replace earlier seeks during a drag. A step or mark needs the landed frame.
            if (waitForSeek && _seek is { } seek && _position != null && !await FinishSeekAsync(seek, _position, version))
            {
                return false;
            }
            await command(version);
            return true;
        }
        catch (Exception error)
        {
            // Report the failed call once and leave the queue usable for the next file.
            if (IsCurrent(version))
            {
                reportError(error);
            }
            return false;
        }
    }

    private async Task<bool> FinishSeekAsync(PendingSeek seek, SeekPosition position, int version, bool requirePicture = false)
    {
        SeekOutcome? outcome;
        try
        {
            outcome = await position.WaitAsync(SeekTimeout);
        }
        catch (TimeoutException) when (IsCurrent(version))
        {
            // Keep the seek, because a late picture still confirms its position.
            // This command never runs. Marks clicked after it expected its result.
            _refusedMarks = _marks;
            _steps = null;
            throw;
        }

        if (!IsCurrent(version))
        {
            return false;
        }

        // A failed seek must not consume the next recovery command.
        if (outcome != null)
        {
            if (outcome == SeekOutcome.End)
            {
                position.ConfirmEnd(player.CurTime);
            }
            seek.Dispose();
            _seek = null;
        }
        return !requirePicture || outcome == SeekOutcome.Picture;
    }
}
