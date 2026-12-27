using System;
using System.Globalization;

namespace ClipChopper.Domain.Output;

public readonly record struct HistoryRetryPolicy
{
    // Bound the scheduled wait after publication, including when the user has cancelled.
    private const int MaxRetries = 5;
    private const int MaxDelayMs = 200;

    public int Count { get; }
    public int DelayMs { get; }

    public HistoryRetryPolicy(string? count, string? delayMs, HistoryRetryPolicy? defaults)
    {
        Count = int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out var retries) && retries is >= 0 and <= MaxRetries
            ? retries
            : defaults?.Count ?? throw new InvalidOperationException("Invalid embedded history retry count.");
        DelayMs = int.TryParse(delayMs, NumberStyles.None, CultureInfo.InvariantCulture, out var delay) && delay is >= 1 and <= MaxDelayMs
            ? delay
            : defaults?.DelayMs ?? throw new InvalidOperationException("Invalid embedded history retry delay.");
    }
}
