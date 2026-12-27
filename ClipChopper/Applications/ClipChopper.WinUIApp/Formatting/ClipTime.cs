using System;
using System.Globalization;

namespace ClipChopper.WinUIApp.Formatting;

internal static class ClipTime
{
    public static string FormatTimeline(long ticks, long duration)
    {
        var time = TimeSpan.FromTicks(ticks);
        if (duration < TimeSpan.TicksPerHour)
        {
            return FormattableString.Invariant($"{time:mm\\:ss\\.fff}");
        }

        var hours = ticks / TimeSpan.TicksPerHour;
        var width = (duration / TimeSpan.TicksPerHour).ToString(CultureInfo.InvariantCulture).Length;
        var prefix = hours.ToString(CultureInfo.InvariantCulture).PadLeft(width, '0');
        return FormattableString.Invariant($"{prefix}:{time:mm\\:ss\\.fff}");
    }

    public static string Format(long ticks, long duration)
    {
        var time = TimeSpan.FromTicks(ticks);
        var clock = duration >= TimeSpan.TicksPerHour
            ? FormattableString.Invariant($"{ticks / TimeSpan.TicksPerHour}:{time:mm\\:ss\\.FFFFFFF}")
            : FormattableString.Invariant($"{time:m\\:ss\\.FFFFFFF}");
        return clock.TrimEnd('.');
    }
}
