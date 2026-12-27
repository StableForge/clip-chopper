using System;

namespace ClipChopper.Editing.Publication;

internal sealed record PickedFileSnapshot(string Path, FileId Id, long Length, DateTime Written);
