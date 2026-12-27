using System;
using System.Threading.Tasks;
using FlyleafLib.MediaPlayer;

namespace ClipChopper.WinUIApp.Editor;

/// <summary>
/// Tracks one Flyleaf seek. A newer slider position can supersede an earlier request.
/// </summary>
internal sealed class PendingSeek : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
    private readonly TaskCompletionSource<bool> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Player _player;
    private readonly long? _targetMs;
    private readonly long _durationMs;
    private volatile bool _started;
    private volatile bool _atEnd;
    private volatile bool _waitingForPicture;
    private bool _disposed;

    public PendingSeek(Player player, long? position)
    {
        _player = player;
        _targetMs = position / TimeSpan.TicksPerMillisecond;
        _durationMs = player.Duration / TimeSpan.TicksPerMillisecond;
        player.SeekStarted += Started;
        player.SeekResultCompleted += Completed;
        player.BufferingCompleted += Buffered;
    }

    public Task<bool> WaitAsync() => _ready.Task.WaitAsync(Timeout);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _player.SeekStarted -= Started;
        _player.SeekResultCompleted -= Completed;
        _player.BufferingCompleted -= Buffered;
        _ready.TrySetResult(false);
    }

    private void Started(object? sender, int milliseconds)
    {
        // Relative seek buttons also report their target here.
        _atEnd = milliseconds > 0 && milliseconds == _durationMs;
        _started = _targetMs == null || _targetMs == milliseconds;
    }

    private void Completed(object? sender, FlyleafSeekResult result)
    {
        // The worker can still report a previous seek after this listener attaches.
        if (!_started || (_targetMs != null && result.Milliseconds >= 0 && result.Milliseconds != _targetMs))
        {
            return;
        }

        if (result.Cancelled || result.Milliseconds < 0)
        {
            // The duration is a valid cut boundary even though no frame starts there.
            _ready.TrySetResult(!result.Cancelled && _atEnd);
        }
        else if (_player.IsPlaying && _player.Video.IsOpened)
        {
            // During playback Flyleaf reports the seek before it displays the first picture.
            _waitingForPicture = true;
        }
        else
        {
            _ready.TrySetResult(true);
        }
    }

    private void Buffered(object? sender, BufferingCompletedArgs result)
    {
        if (_waitingForPicture)
        {
            _ready.TrySetResult(result.Success);
        }
    }
}
