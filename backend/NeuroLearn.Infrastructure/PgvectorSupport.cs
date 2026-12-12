using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;

namespace NeuroLearn.Infrastructure;

/// <summary>
/// Whether the <c>vector</c> extension (pgvector) is actually installed on a given database - checked at runtime,
/// never assumed from environment or configuration. Cached per connection string (not globally) so a single test
/// process can correctly distinguish a pgvector-enabled database from a plain one across different connections,
/// which a process-wide cache would get wrong.
/// </summary>
public static class PgvectorSupport
{
    private static readonly ConcurrentDictionary<string, Task<bool>> Cache = new();

    public static Task<bool> IsAvailableAsync(LearningDb db, CancellationToken ct)
    {
        var key = db.Database.GetConnectionString() ?? "";
        return Cache.GetOrAdd(key, _ => CheckAsync(db, ct));
    }

    private static async Task<bool> CheckAsync(LearningDb db, CancellationToken ct)
    {
        var rows = await db.Database.SqlQueryRaw<int>(
            "SELECT 1 AS \"Value\" FROM pg_extension WHERE extname = 'vector'").ToListAsync(ct);
        return rows.Count > 0;
    }
}
