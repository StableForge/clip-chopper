using System.Threading;
using System.Threading.Tasks;
using ClipChopper.Compression.TargetSize;

namespace ClipChopper.Editing.Publication;

internal sealed class ProtectedOutput(PendingOutput output) : IEncodedFile
{
    public long SizeBytes { get; } = output.ProtectContents();

    public Task<string> PublishAsync(CancellationToken cancellationToken) => output.PublishAsync(cancellationToken);

    public void Dispose() => output.Dispose();
}
