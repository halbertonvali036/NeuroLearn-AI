# RAG Architecture

## pgvector: runtime-detected, not assumed

The spec's preference order is "pgvector if the environment supports it, otherwise a clearly identified PostgreSQL full-text fallback." Earlier in the project, local dev Postgres couldn't run `CREATE EXTENSION vector` (no prebuilt Windows binary, full VS C++ toolchain needed to build from source), so the fallback was built first and documented as the only path (see `docs/TECHNICAL_AUDIT.md`, a Stage-A snapshot — it reflects that point in time, not current behavior).

That has since changed: `PgvectorSupport.IsAvailableAsync` checks `pg_extension` on the **actual connected database** at runtime (cached per connection string, never assumed from config or environment), and `HybridDocumentContextProvider` uses a real indexed ANN query (`ORDER BY "EmbeddingVector" <=> query`, backed by the HNSW index added in the `AddPgvectorEmbeddingColumn` migration) whenever pgvector is present — which includes the production Railway Postgres. Nothing above `IDocumentContextProvider` needs to know which path ran.

## What's actually implemented: a genuine hybrid

Rather than faking semantic search, embeddings are real and stored, and ranked either by a real pgvector ANN index or in application code, chosen per-connection at runtime:

1. **Embeddings**: Postgres native array columns (`real[]` via Npgsql) are always populated, plus a dedicated pgvector `EmbeddingVector` column (HNSW-indexed) kept in sync wherever the extension is available. Each `DocumentChunk` gets a nullable embedding (`gemini-embedding-001`) plus the `EmbeddingModel` name that produced it — so a future embedding-model change doesn't silently compare incompatible vector spaces; chunks from a stale model are treated as unembedded until re-embedded.
2. **Full-text fallback**: a generated `tsvector` column on `DocumentChunk.Text` using Postgres's `'simple'` configuration (not `'english'`) — deliberately language-agnostic (no stemming) because the app is trilingual (en/az/tr) and Postgres ships no built-in Azerbaijani text-search config. Backed by a GIN index.
3. **Combined ranking**: for a given query, the semantic signal is a real pgvector ANN query where available, falling back per-chunk to in-memory cosine similarity only where pgvector coverage is missing (bounded per-document chunk count — cheap at this scale); full-text `ts_rank` covers every chunk (embedded or not); the two signals are combined with a simple normalized weighted sum — not a trained reranker. When no provider is configured, or an embedding call fails, retrieval degrades to full-text-only rather than breaking the tutor turn.

## Processing pipeline

```
Upload → extract text (DocumentWorker, pre-existing) → chunk into DocumentChunk (pre-existing, 1600 chars)
                           │
                           ├──► DocumentIntelligenceWorker: AI summary/keywords/concept suggestions (chat model)
                           └──► DocumentEmbeddingWorker: per-chunk embeddings (embedding model)
```

The two AI-driven workers run independently after extraction completes — a chat-model outage doesn't block embedding backfill and vice versa. `DocumentEmbeddingWorker` claims a document only while it still has unembedded chunks, processes a bounded batch per claim, and releases the claim for the next poll cycle if chunks remain — this makes it naturally resumable for large documents without a dedicated "in progress" status machine. If no provider is configured, the worker simply doesn't burn its retry budget — it starts working the moment a key is added.

## Retrieval flow (what the AI Tutor actually calls)

`TutorService` calls `IDocumentContextProvider.GetRelevantChunksAsync(ownerId, documentId, query, maxChunks, ct)` — unchanged across this entire pipeline's evolution (keyword stopgap → hybrid). Ownership is checked first (`LearningDocument.OwnerId == ownerId && Status == Completed`); a mismatched owner or incomplete document returns an empty result, never an error that could leak existence.

## Citation integrity

The `"TutorTurn"` schema asks the model for `citations: [{documentId, chunkId, quote}]`. This is **not just a prompt instruction** — `TutorService` validates every returned `chunkId` against the actual `AiSource.Id` values that were sent as `UntrustedSources` for that call, and drops any citation that doesn't match a genuinely-provided chunk. A citation on screen is therefore guaranteed to point at real retrieved content, not a model-invented reference.

## What the Tutor tells the student

The tutor distinguishes document-grounded answers from general knowledge by construction: retrieved chunks are the only document content in the prompt, framed explicitly as untrusted reference material (see `docs/SECURITY.md` §2); if retrieval returns nothing relevant, the model has nothing document-specific to cite and the instruction tells it to say so rather than invent content.

## Known limitations

- Ranking is a simple weighted combination, not a trained or extensively tuned reranker — reasonable for a hackathon demo, a documented simplification rather than an oversight.
- Cosine similarity runs in application code, bounded by per-document chunk count (hundreds at most, given the 5MB/120-page document caps) — this would not scale to a corpus-wide semantic search across thousands of documents; that's explicitly out of scope (retrieval is always scoped to one student-selected document, never cross-document).
- OCR is implemented (Tesseract + pdftoppm, `eng+tur+aze`, bounded by a page cap and timeout — see `DocumentTextExtractor.ExtractPdfAsync`, deployed via `backend/Dockerfile`); a scanned PDF is OCR'd rather than rejected. Extraction only fails explicitly (`UnsupportedDocument`) when OCR itself is disabled, unavailable, or exceeds its page/time bounds.
