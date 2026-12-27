using System;
using System.Text.RegularExpressions;
using ClipChopper.Domain.Media;

namespace ClipChopper.Domain.Output;

internal static partial class OutputNameRules
{
    // NTFS limits one name, including its extension, independently of the full path.
    private const int MaxFileNameLength = 255;

    [GeneratedRegex(@"[<>:""/\\|?*\x00-\x1f]")]
    private static partial Regex InvalidCharacter();

    [GeneratedRegex(@"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|(COM|LPT)[1-9¹²³]) *(\.|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ReservedDeviceName();

    public static string? SuffixError(DuplicateSuffix suffix) =>
        suffix is DuplicateSuffix.Parentheses or DuplicateSuffix.Underscore ? null : "Choose a duplicate suffix.";

    public static string FileName(string stem, VideoExtension extension, DuplicateSuffix suffix, int index)
    {
        if (index < 0)
        {
            throw new ArgumentException("Use a nonnegative file number.");
        }

        if (SuffixError(suffix) is { } error)
        {
            throw new ArgumentException(error);
        }

        var number = index == 0 ? string.Empty : suffix == DuplicateSuffix.Parentheses ? $" ({index})" : $"_{index}";
        var name = stem + number + extension.Suffix;
        if (name.Length > MaxFileNameLength)
        {
            var message = index == 0
                ? $"The file name exceeds {MaxFileNameLength} characters. Shorten the name."
                : $"The numbered file name exceeds {MaxFileNameLength} characters. Choose a shorter or unique name.";
            throw new ArgumentException(message);
        }

        return name;
    }

    public static string ValidateStem(string stem)
    {
        if (string.IsNullOrWhiteSpace(stem))
        {
            throw new ArgumentException("The template produced an empty name.");
        }
        if (InvalidCharacter().IsMatch(stem))
        {
            throw new ArgumentException("Remove invalid file name characters.");
        }
        if (ReservedDeviceName().IsMatch(stem))
        {
            throw new ArgumentException("Windows reserves this name. Choose another name.");
        }

        return stem;
    }
}
