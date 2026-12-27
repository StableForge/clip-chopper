using System;
using System.IO;

namespace ClipChopper.Editing.Publication;

// Snapshot the picker result before any more asynchronous work.
public sealed class PickedFile
{
    private readonly PickedFileSnapshot? _confirmed;

    public PickedFile(string path)
    {
        Path = path;
        if (File.Exists(path))
        {
            _confirmed = Inspect(path);
        }
    }

    public string Path { get; }

    internal bool ReplacesFile => _confirmed != null;

    internal PickedFileSnapshot? CaptureSource(string source)
    {
        var recording = ReplacesFile ? Inspect(source) : null;
        if (string.Equals(source, System.IO.Path.GetFullPath(Path), StringComparison.OrdinalIgnoreCase) ||
            (recording != null && recording.Id == _confirmed?.Id))
        {
            throw new InvalidOperationException("Choose a different file from the source recording.");
        }

        return recording;
    }

    internal void Publish(string temporaryPath, PickedFileSnapshot? recording)
    {
        // The frame check and the export open the recording separately. Let a recorder keep writing.
        if (recording != null && recording != Inspect(recording.Path))
        {
            throw new IOException("The recording changed during export. Save to a new file or wait until recording stops.");
        }

        if (_confirmed != null && _confirmed != Inspect(Path))
        {
            throw new IOException("The selected file changed. Choose a destination again.");
        }

        File.Move(temporaryPath, Path, overwrite: _confirmed != null);
    }

    private static PickedFileSnapshot Inspect(string path)
    {
        using var handle = File.OpenHandle(path, share: FileShare.ReadWrite | FileShare.Delete);
        return new PickedFileSnapshot(path, FileId.Read(handle), RandomAccess.GetLength(handle), File.GetLastWriteTimeUtc(handle));
    }
}
