using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using ClipChopper.Configuration;
using ClipChopper.Domain.Output;
using ClipChopper.Logging;

namespace ClipChopper.Editing.Publication;

internal static class SaveHistory
{
    public static async Task<string?> AppendAsync(
        string folder,
        string source,
        EncodingRange range,
        string output,
        bool share,
        HistoryRetryPolicy retry
    )
    {
        try
        {
            var path = Path.Combine(folder, AppConstants.HistoryFileName);
            var entry = new SaveHistoryEntry(
                ClipChopper: 2,
                DateTime.UtcNow,
                source,
                range.Start,
                range.Stop,
                Path.GetFullPath(output),
                share ? "share" : "trim"
            );
            var line = JsonSerializer.SerializeToUtf8Bytes(entry);
            FileStream file;
            for (var attempt = 0; ; attempt++)
            {
                if (File.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                {
                    return $"The video is safe. {AppConstants.HistoryFileName} points to another file.";
                }

                try
                {
                    file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
                    break;
                }
                catch (IOException error) when (error.HResult == WindowsFileHResults.SharingViolation)
                {
                    if (attempt >= retry.Count)
                    {
                        return $"The video is safe. {AppConstants.HistoryFileName} was busy, so a file from this save is missing from history.";
                    }

                    await Task.Delay(retry.DelayMs);
                }
            }

            using (file)
            {
                if (file.Length != 0 && !CanAppend(file))
                {
                    return $"The video is safe. Check {AppConstants.HistoryFileName} for another format or an incomplete last line.";
                }

                file.Seek(0, SeekOrigin.End);
                file.Write(line);
                file.WriteByte((byte)'\n');
                return null;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return $"The video is safe. Make sure that you can write to {AppConstants.HistoryFileName} beside {SettingsFile.FileName}.";
        }
    }

    private static bool CanAppend(FileStream file)
    {
        // Check the format and the last line boundary without reading the whole history.
        ReadOnlySpan<byte> prefix = "{\"ClipChopper\":2,"u8;
        if (file.Length <= prefix.Length)
        {
            return false;
        }

        Span<byte> start = stackalloc byte[prefix.Length];
        file.ReadExactly(start);
        file.Seek(-1, SeekOrigin.End);
        return start.SequenceEqual(prefix) && file.ReadByte() == '\n';
    }
}

file sealed record SaveHistoryEntry(
    int ClipChopper,
    DateTime SavedAtUtc,
    string Source,
    TimeSpan Start,
    TimeSpan End,
    string Output,
    string Kind);
