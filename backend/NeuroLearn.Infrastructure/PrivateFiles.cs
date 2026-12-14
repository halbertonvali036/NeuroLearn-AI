using NeuroLearn.Application;
using NeuroLearn.Domain;

namespace NeuroLearn.Infrastructure;

/// <summary>
/// Stores uploaded document bytes in Postgres (<see cref="FileBlob"/>) rather than the local filesystem, so
/// uploads survive container restarts/redeploys on hosts with no persistent disk (Render's free tier). Bounded
/// by the existing per-file/per-user upload quotas enforced in <see cref="Documents"/>, so this never grows
/// unbounded. Scoped (not singleton) because it depends on the per-request <see cref="LearningDb"/>.
/// </summary>
public sealed class DatabasePrivateFiles(LearningDb db) : IPrivateFiles
{
    public async Task StoreAsync(Guid key, Stream data, CancellationToken cancellationToken)
    {
        await using var buffer = new MemoryStream();
        await data.CopyToAsync(buffer, cancellationToken);
        db.FileBlobs.Add(new FileBlob { Id = key, Data = buffer.ToArray() });
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<Stream> OpenAsync(Guid key, CancellationToken cancellationToken)
    {
        var blob = await db.FileBlobs.FindAsync([key], cancellationToken) ??
            throw new FileNotFoundException("No stored file matches the requested key.");
        return new MemoryStream(blob.Data, writable: false);
    }

    public async Task DeleteAsync(Guid key, CancellationToken cancellationToken)
    {
        var blob = await db.FileBlobs.FindAsync([key], cancellationToken);
        if (blob is null) return;
        db.FileBlobs.Remove(blob);
        await db.SaveChangesAsync(cancellationToken);
    }
}
