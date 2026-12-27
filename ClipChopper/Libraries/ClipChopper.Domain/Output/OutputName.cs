using System;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using ClipChopper.Domain.Media;

namespace ClipChopper.Domain.Output;

public sealed partial record OutputName(string Stem, bool UsedCreationTime)
{
    // ShadowPlay adds a counter after the seconds. OBS separates time fields with hyphens.
    private const string Timestamp = @"(?<![0-9])(?:[0-9]{4}\.[0-9]{2}\.[0-9]{2} - [0-9]{2}\.[0-9]{2}\.[0-9]{2}"
        + @"|[0-9]{4}-[0-9]{2}-[0-9]{2} [0-9]{2}-[0-9]{2}-[0-9]{2})(?![0-9])";
    private static readonly string[] Formats = ["yyyy.MM.dd - HH.mm.ss", "yyyy-MM-dd HH-mm-ss"];

    [GeneratedRegex(Timestamp, RegexOptions.RightToLeft)]
    private static partial Regex RecordingTimestamp();

    [GeneratedRegex("<[^<>]*>")]
    private static partial Regex Placeholder();

    public string Stem { get; } = OutputNameRules.ValidateStem(Stem);

    public static OutputName Render(string template, string sourceName, DateTime creationTime)
    {
        if (string.IsNullOrWhiteSpace(template))
        {
            throw new ArgumentException("Enter a name template.");
        }
        if (string.IsNullOrWhiteSpace(sourceName))
        {
            throw new ArgumentException("Choose a source file.");
        }

        var source = Path.GetFileNameWithoutExtension(sourceName);
        var stamp = RecordingTimestamp().Match(source).Value;
        var known = DateTime.TryParseExact(stamp, Formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var start);
        var fallback = false;
        var stem = Placeholder().Replace(template, Expand);
        return new OutputName(stem, fallback);

        string Expand(Match match)
        {
            var token = match.Value[1..^1];
            if (token == "FILENAME")
            {
                return source;
            }
            const string prefix = "START:";
            if (!token.StartsWith(prefix, StringComparison.Ordinal))
            {
                throw new ArgumentException("Use only <FILENAME> or <START:format> as placeholders.");
            }

            var format = token[prefix.Length..];
            if (string.IsNullOrWhiteSpace(format))
            {
                throw new ArgumentException("Enter a time format such as <START:HHmm>.");
            }

            fallback = !known;
            try
            {
                return (known ? start : creationTime).ToString(format, CultureInfo.InvariantCulture);
            }
            catch (FormatException)
            {
                throw new ArgumentException("Invalid time format. Try <START:HHmm>.");
            }
        }
    }

    public string FileName(VideoExtension extension, DuplicateSuffix suffix) =>
        FileName(extension, suffix, index: 0);

    public string FileName(VideoExtension extension, DuplicateSuffix suffix, int index) =>
        OutputNameRules.FileName(Stem, extension, suffix, index);
}
