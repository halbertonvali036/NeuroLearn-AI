using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NeuroLearn.Application;
using NeuroLearn.Domain;
using NpgsqlTypes;

namespace NeuroLearn.Infrastructure;

/// <summary>
/// Real RAG retrieval replacing the earlier keyword-overlap stopgap. Combines two independent signals per chunk:
/// semantic similarity against a query embedding, and Postgres full-text rank via the generated
/// <c>SearchVector</c> column (always available — the fallback for unembedded chunks, for whenever the embedding
/// call itself fails, and for every environment where pgvector simply isn't installed). Each signal is
/// independently normalized to its own max within the candidate set, then combined with a weighted sum (0.6
/// semantic / 0.4 full-text) — a hackathon-appropriate hybrid, not a tuned reranker. If semantic retrieval is
/// skipped or fails, semantic scores default to 0 for every chunk, which degrades the combination to
/// full-text-only ranking without any special-cased branch.
///
/// The semantic signal itself has two implementations, chosen at runtime (never assumed from configuration):
/// when pgvector is actually installed on the connected database (<see cref="PgvectorSupport"/>), it's a real
/// indexed ANN query (<c>ORDER BY "EmbeddingVector" &lt;=&gt; query</c>, backed by the HNSW index added in the
/// AddPgvectorEmbeddingColumn migration) run directly in Postgres. Everywhere else (confirmed: local dev Postgres
/// 17 has no pgvector build available), it's the original in-memory cosine-similarity loop over the plain
/// Postgres <c>real[]</c> column, which is fine at the per-document chunk counts this app allows. Both paths
/// respect the same stale-embedding-model exclusion (a chunk's embedding only counts if it was produced by the
/// currently-configured model).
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
                if (await PgvectorSupport.IsAvailableAsync(db, cancellationToken))
                    semanticScores = await IndexedVectorScoresAsync(documentId, queryVector, configuredModel, cancellationToken);
                // Per-chunk fallback, not an all-or-nothing branch: even when pgvector is available, a chunk that
                // was embedded before the EmbeddingVector backfill caught up (or on a database where pgvector was
                // enabled after some chunks already had only a real[] embedding) must still be found via the
                // in-memory path rather than becoming invisible to semantic ranking just because the indexed
                // query above didn't cover it. This loop only fills gaps `semanticScores` doesn't already have.
                foreach (var candidate in candidates)
                    if (!semanticScores.ContainsKey(candidate.Id) && candidate.Embedding is { } vector && candidate.EmbeddingModel == configuredModel)
                    {
                        var similarity = CosineSimilarity(queryVector, vector);
                        if (similarity > 0) semanticScores[candidate.Id] = similarity;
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

    /// <summary>
    /// Real indexed similarity search: the HNSW index on "EmbeddingVector" makes this a genuine ANN query, not a
    /// C# scan. Cosine distance (`&lt;=&gt;`) is converted to a similarity score (1 - distance) so it's on the
    /// same scale the fallback C# cosine-similarity path already produces. Scoped to this one document, this
    /// owner's chunks only (via the join to Sections already filtered by documentId in the caller's ownership
    /// check), and only embeddings from the currently-configured model — a chunk embedded under a different,
    /// stale model is excluded exactly like the in-memory fallback path excludes it.
    /// </summary>
    private async Task<Dictionary<Guid, double>> IndexedVectorScoresAsync(Guid documentId, float[] queryVector, string configuredModel, CancellationToken ct)
    {
        var literal = "[" + string.Join(',', queryVector.Select(v => v.ToString(CultureInfo.InvariantCulture))) + "]";
        var rows = await db.Database.SqlQuery<VectorScoreRow>($"""
            SELECT c."Id" AS "Id", 1 - (c."EmbeddingVector" <=> {literal}::vector) AS "Similarity"
            FROM "Chunks" c JOIN "Sections" s ON s."Id" = c."SectionId"
            WHERE s."DocumentId" = {documentId} AND c."EmbeddingVector" IS NOT NULL AND c."EmbeddingModel" = {configuredModel}
            ORDER BY c."EmbeddingVector" <=> {literal}::vector
            """).ToListAsync(ct);
        return rows.Where(r => r.Similarity > 0).ToDictionary(r => r.Id, r => r.Similarity);
    }

    private sealed record VectorScoreRow(Guid Id, double Similarity);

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
