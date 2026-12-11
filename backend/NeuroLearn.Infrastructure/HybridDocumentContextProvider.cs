using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NeuroLearn.Application;
using NeuroLearn.Domain;
using NpgsqlTypes;

namespace NeuroLearn.Infrastructure;

/// <summary>
/// Real RAG retrieval replacing the earlier keyword-overlap stopgap. Combines two independent signals per chunk:
/// cosine similarity against a query embedding (when the chunk has one from the currently-configured embedding
/// model — no pgvector in this environment, so vectors are plain Postgres <c>real[]</c> and similarity is computed
/// in-memory, which is fine at the per-document chunk counts this app allows), and Postgres full-text rank via the
/// generated <c>SearchVector</c> column (always available, the fallback for unembedded chunks and for whenever the
/// embedding call itself fails). Each signal is independently normalized to its own max within the candidate set,
/// then combined with a simple weighted sum (0.6 semantic / 0.4 full-text) — a hackathon-appropriate hybrid, not a
/// tuned reranker. If semantic retrieval is skipped or fails, semantic scores default to 0 for every chunk, which
/// degrades the combination to full-text-only ranking without any special-cased branch.
/// </summary>
public sealed class HybridDocumentContextProvider(LearningDb db, IAiOrchestrator orchestrator, IOptions<AiProviderOptions> options) : IDocumentContextProvider
{
    private const double SemanticWeight = 0.6;
    private const double FullTextWeight = 0.4;

    public async Task<IReadOnlyList<AiSource>> GetRelevantChunksAsync(Guid ownerId, Guid documentId, string query, int maxChunks, CancellationToken cancellationToken)
    {
        var owns = await db.Documents.AnyAsync(d => d.Id == documentId && d.OwnerId == ownerId && d.Status == DocumentStatus.Completed, cancellationToken);
        if (!owns) return [];

        var candidates = await (from chunk in db.Chunks.AsNoTracking()
            join section in db.Sections.AsNoTracking() on chunk.SectionId equals section.Id
            where section.DocumentId == documentId
            select new
            {
                chunk.Id,
                chunk.Text,
                chunk.Embedding,
                chunk.EmbeddingModel,
                FtsScore = EF.Property<NpgsqlTsVector>(chunk, "SearchVector").Rank(EF.Functions.PlainToTsQuery("simple", query)),
            }).ToListAsync(cancellationToken);
        if (candidates.Count == 0) return [];

        var configuredModel = options.Value.EmbeddingModel ?? "gemini-embedding-001";
        var semanticScores = new Dictionary<Guid, double>();
        if (orchestrator.IsConfigured)
        {
            try
            {
                var queryVector = await orchestrator.EmbedAsync(ownerId, query, cancellationToken);
                foreach (var candidate in candidates)
                {
                    if (candidate.Embedding is { } vector && candidate.EmbeddingModel == configuredModel)
                    {
                        var similarity = CosineSimilarity(queryVector, vector);
                        if (similarity > 0) semanticScores[candidate.Id] = similarity;
                    }
                }
            }
            catch (AiProviderException)
            {
                // Embedding the query failed (rate-limited, unavailable, whatever) — fall back to full-text-only
                // ranking for this call rather than letting it break the tutor turn. semanticScores stays empty.
            }
        }

        var maxFts = candidates.Max(c => (double)c.FtsScore);
        var maxSemantic = semanticScores.Count == 0 ? 0 : semanticScores.Values.Max();

        return candidates
            .Select(c => new
            {
                c.Id,
                c.Text,
                Score = FullTextWeight * (maxFts > 0 ? c.FtsScore / maxFts : 0)
                    + SemanticWeight * (maxSemantic > 0 && semanticScores.TryGetValue(c.Id, out var sem) ? sem / maxSemantic : 0),
            })
            .OrderByDescending(c => c.Score)
            .Take(maxChunks)
            .Select(c => new AiSource(c.Id, c.Text))
            .ToArray();
    }

    private static double CosineSimilarity(float[] a, float[] b)
    {
        if (a.Length != b.Length) return 0;
        double dot = 0, normA = 0, normB = 0;
        for (var i = 0; i < a.Length; i++)
        {
            dot += a[i] * b[i];
            normA += a[i] * a[i];
            normB += b[i] * b[i];
        }
        if (normA == 0 || normB == 0) return 0;
        return dot / (Math.Sqrt(normA) * Math.Sqrt(normB));
    }
}
