using System;
using System.Threading.Tasks;

namespace ClipChopper.Editing.Playback;

public enum SeekOutcome
{
    Failed,
    Picture,
    End,
}

/// <summary>
/// A player can report the requested time before it has a picture there.
/// A late picture still confirms that time after the first command gives up.
/// </summary>
public sealed class SeekPosition(long reportedTime, Task<SeekOutcome> completion)
{
    private bool _timedOut;
    private SeekOutcome? _outcome;

    public async Task<SeekOutcome?> WaitAsync(TimeSpan timeout)
    {
        if (_timedOut && !completion.IsCompleted)
        {
            return null;
        }

        try
        {
            _outcome = await completion.WaitAsync(timeout);
            return _outcome;
        }
        catch (TimeoutException)
        {
            _timedOut = true;
            throw;
        }
    }

    // The decoder can land on a short final frame instead of the requested boundary.
    public void ConfirmEnd(long landedTime) => reportedTime = landedTime;

    public long? MarkTime(long current, long duration)
    {
        if (current != reportedTime)
        {
            return current;
        }

        return _outcome switch
        {
            SeekOutcome.Picture => current,
            // No frame starts at the end. Use the full duration even if the player rounded it.
            SeekOutcome.End => duration,
            _ => null,
        };
    }
}
