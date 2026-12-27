using System;
using System.Threading;

namespace ClipChopper.WinUIApp.Editor;

/// <summary>
/// Frame steps in one direction that wait for the player. More steps can join until the worker takes them.
/// </summary>
internal sealed class FrameSteps(int count, FrameSteps? previous)
{
    private const int Taken = int.MinValue;
    private int _count = count;
    // Reversing direction starts another batch, but the slider replaces the whole sequence.
    private readonly FrameSteps? _first = previous?._first ?? previous;
    private volatile bool _cancelled;

    public bool Cancelled => (_first ?? this)._cancelled;

    public void Cancel() => (_first ?? this)._cancelled = true;

    public bool TryAdd(int steps)
    {
        var current = Volatile.Read(ref _count);
        // Opposite steps do not cancel out, because the first or last frame can stop one of them.
        if (current == Taken || Math.Sign(current) != Math.Sign(steps))
        {
            return false;
        }

        // Only the window thread adds steps, so a failed exchange means that the worker took them.
        return Interlocked.CompareExchange(ref _count, current + steps, current) == current;
    }

    public int Take() => Interlocked.Exchange(ref _count, Taken);
}
