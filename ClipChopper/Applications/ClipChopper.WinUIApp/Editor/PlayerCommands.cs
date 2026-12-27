using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FlyleafLib.MediaPlayer;

namespace ClipChopper.WinUIApp.Editor;

/// <summary>
/// The window queues commands in click order. Only the slow player calls run on worker threads.
/// </summary>
internal sealed class PlayerCommands(Player player, Action<Exception> reportError)
{
    private Task _last = Task.CompletedTask;
    private FrameSteps? _steps;
    private PendingSeek? _seek;
    private long? _failedPosition;
    private PendingSeek? _replay;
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
        _failedPosition = null;
        _steps = null;
        _seek?.Dispose();
        _seek = null;
        CancelReplay();
    }

    public void Seek(Action seek, long? position)
    {
        CancelReplay();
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
            player.Config.Playback.SeekAccurate = accurate;
            seek();
            // A relative jump past the end does nothing and sends no completion event.
            if (position == null && player.CurTime == start)
            {
                return;
            }
            _seek?.Dispose();
            _seek = pending;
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
            CancelReplay();
            return;
        }

        Enqueue(TogglePlaybackAsync);
    }

    private void CancelReplay()
    {
        _replay?.Dispose();
        _replay = null;
    }

    private async Task TogglePlaybackAsync(int version)
    {
        var atEnd = player.Status == Status.Paused && player.Duration > 0 && player.CurTime >= player.Duration;
        if (player.Status != Status.Ended && !atEnd)
        {
            await RunOnWorkerAsync(version, player.TogglePlayPause);
            return;
        }

        // Flyleaf ignores Play until the seek leaves the ended state.
        using var replay = new PendingSeek(player, 0);
        _replay = replay;
        try
        {
            player.Seek(0);
            if (!await replay.WaitAsync() || _replay != replay || player.Status != Status.Paused)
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

        var version = _version;
        var steps = new FrameSteps(count);
        Run(() => ShowFrames(steps.Take(), version));
        _steps = steps;
    }

    public async Task<bool> MarkAsync(Func<long, bool> mark, Task<bool> previous)
    {
        bool? accepted = null;
        var current = await RunOnWindow(() =>
        {
            var time = player.CurTime;
            if (time != _failedPosition)
            {
                accepted = mark(time);
            }
        });

        // An impossible boundary leaves the previous mark unchanged, including any earlier failure.
        return current && accepted.HasValue && (accepted.Value || await previous);
    }

    private bool IsCurrent(int version) => version == Volatile.Read(ref _version);

    private void ShowFrames(int steps, int version)
    {
        if (!player.Video.IsOpened || player.VideoDecoder == null || (steps < 0 && player.CurTime <= 0))
        {
            return;
        }

        for (; steps > 0 && IsCurrent(version); steps--)
        {
            player.ShowFrameNext();
        }

        if (steps < 0 && player.Status == Status.Ended && IsCurrent(version))
        {
            ShowPreviousFrame();
            steps++;
        }

        var start = player.CurTime;
        if (steps < -1 && IsCurrent(version))
        {
            // A single jump avoids decoding from the previous key frame for every click.
            player.ShowFrame(Math.Max(0, player.VideoDecoder.GetFrameNumber(start) + steps));
        }

        // A variable frame rate can leave the player at the same time after a jump.
        if (steps < 0 && start > 0 && IsCurrent(version) && player.CurTime >= start)
        {
            ShowPreviousFrame();
        }
    }

    private void ShowPreviousFrame()
    {
        player.ShowFramePrev();
        // Flyleaf leaves playback in reverse after ShowFramePrev.
        player.ReversePlayback = false;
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
            if (waitForSeek && _seek is { } seek)
            {
                try
                {
                    var landed = await seek.WaitAsync();
                    if (!IsCurrent(version))
                    {
                        return false;
                    }
                    // A failed seek must not consume the next recovery command.
                    _failedPosition = landed ? null : player.CurTime;
                }
                finally
                {
                    seek.Dispose();
                    _seek = null;
                }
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
}
