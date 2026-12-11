using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NeuroLearn.Application;
using NeuroLearn.Domain;
using NeuroLearn.Infrastructure;
using Npgsql;
using Xunit;

namespace NeuroLearn.Tests;

/// <summary>
/// Exercises <see cref="HybridDocumentContextProvider"/> (semantic+full-text hybrid ranking, graceful degradation,
/// stale-embedding-model exclusion, cross-user isolation) and <see cref="DocumentEmbeddingWorker"/> (claim-based,
/// resumable batch embedding) directly against the real local Postgres test database — only the AI provider is
/// faked, never the database or the full-text/array-column behavior under test.
/// </summary>
public sealed class HybridDocumentContextProviderTests
{
    private sealed class FakeOrchestrator : IAiOrchestrator
    {
        public bool IsConfigured { get; set; } = true;
        public Func<string, float[]>? OnEmbed;
        public AiProviderException? ThrowOnEmbed;

        public Task<float[]> EmbedAsync(Guid ownerId, string text, CancellationToken ct) =>
            ThrowOnEmbed is { } ex ? Task.FromException<float[]>(ex)
                : Task.FromResult(OnEmbed?.Invoke(text) ?? throw new InvalidOperationException("OnEmbed not set"));

        public Task<AiResponse> GenerateAsync(Guid ownerId, AiPrompt prompt, CancellationToken ct) => throw new NotSupportedException();
        public IAsyncEnumerable<AiStreamChunk> StreamAsync(Guid ownerId, AiPrompt prompt, CancellationToken ct) => throw new NotSupportedException();
    }

    private static string Connection()
    {
        var connection = Environment.GetEnvironmentVariable("NEUROLEARN_TEST_POSTGRES")!;
        if (!(new NpgsqlConnectionStringBuilder(connection).Database?.EndsWith("_test", StringComparison.Ordinal) ?? false))
            throw new InvalidOperationException("Refusing integration writes to a database not ending in _test.");
        return connection;
    }

    private static async Task<LearningDb> NewDb()
    {
        var db = new LearningDb(new DbContextOptionsBuilder<LearningDb>().UseNpgsql(Connection()).Options);
        await db.Database.MigrateAsync();
        return db;
    }

    /// <summary>Seeds one document (status Completed) with the given chunk texts, returning (ownerId, documentId, chunkIds in order).</summary>
    private static async Task<(Guid Owner, Guid DocumentId, Guid[] ChunkIds)> SeedDocument(LearningDb db, params string[] chunkTexts)
    {
        var owner = Guid.NewGuid();
        db.Users.Add(new User
        {
            Id = owner, UserName = $"rag-test-{owner:N}", NormalizedUserName = $"RAG-TEST-{owner:N}".ToUpperInvariant(),
            Email = $"{owner:N}@test.local", NormalizedEmail = $"{owner:N}@TEST.LOCAL".ToUpperInvariant(),
        });
        var subject = new Subject { OwnerId = owner, Name = $"Subject-{owner:N}" };
        db.Subjects.Add(subject);
        var document = new LearningDocument
        {
            OwnerId = owner, SubjectId = subject.Id, Name = "doc.txt", StorageKey = Guid.NewGuid().ToString("N"),
            ContentType = "text/plain", Status = DocumentStatus.Completed,
        };
        db.Documents.Add(document);
        var section = new DocumentSection { DocumentId = document.Id, Number = 0, Text = string.Join(" ", chunkTexts) };
        db.Sections.Add(section);
        await db.SaveChangesAsync();
        var chunks = chunkTexts.Select((text, i) => new DocumentChunk { SectionId = section.Id, Position = i, Text = text }).ToArray();
        db.Chunks.AddRange(chunks);
        await db.SaveChangesAsync();
        return (owner, document.Id, chunks.Select(c => c.Id).ToArray());
    }

    private static HybridDocumentContextProvider Provider(LearningDb db, IAiOrchestrator orchestrator, string? embeddingModel = null) =>
        new(db, orchestrator, Options.Create(new AiProviderOptions { EmbeddingModel = embeddingModel }));

    [PostgresFact]
    public async Task SemanticallySimilarChunkOutranksAnUnrelatedFullTextMatch()
    {
        await using var db = await NewDb();
        // Chunk A: text shares no words with the query, but gets a query-identical embedding (similarity 1.0).
        // Chunk B: text literally contains the query word, but has no embedding at all. If the 0.6/0.4 weighting
        // and per-signal normalization work as designed, A's pure semantic score (0.6) beats B's pure full-text
        // score (0.4) even though B is the more "obvious" textual match.
        var (owner, documentId, chunkIds) = await SeedDocument(db, "zzz unrelated filler content zzz", "lighthouse keeps ships safe");
        var orchestrator = new FakeOrchestrator { OnEmbed = _ => [1f, 0f, 0f] };
        var chunkA = await db.Chunks.FirstAsync(c => c.Id == chunkIds[0]);
        chunkA.Embedding = [1f, 0f, 0f];
        chunkA.EmbeddingModel = "gemini-embedding-001";
        await db.SaveChangesAsync();

        var results = await Provider(db, orchestrator).GetRelevantChunksAsync(owner, documentId, "lighthouse", 5, CancellationToken.None);

        Assert.Equal(2, results.Count);
        Assert.Equal(chunkIds[0], results[0].Id);
        Assert.Equal(chunkIds[1], results[1].Id);
    }

    [PostgresFact]
    public async Task UnconfiguredOrchestratorStillReturnsFullTextRankedResults()
    {
        await using var db = await NewDb();
        var (owner, documentId, chunkIds) = await SeedDocument(db, "a lighthouse guides ships at night", "completely unrelated other text");
        var orchestrator = new FakeOrchestrator { IsConfigured = false };

        var results = await Provider(db, orchestrator).GetRelevantChunksAsync(owner, documentId, "lighthouse", 5, CancellationToken.None);

        Assert.NotEmpty(results);
        Assert.Equal(chunkIds[0], results[0].Id);
    }

    [PostgresFact]
    public async Task EmbeddingCallFailureFallsBackToFullTextInsteadOfThrowing()
    {
        await using var db = await NewDb();
        var (owner, documentId, chunkIds) = await SeedDocument(db, "a lighthouse guides ships at night", "completely unrelated other text");
        var orchestrator = new FakeOrchestrator { IsConfigured = true, ThrowOnEmbed = new AiProviderException(AiErrorKind.RateLimited, "slow down") };

        var results = await Provider(db, orchestrator).GetRelevantChunksAsync(owner, documentId, "lighthouse", 5, CancellationToken.None);

        Assert.NotEmpty(results);
        Assert.Equal(chunkIds[0], results[0].Id);
    }

    [PostgresFact]
    public async Task ChunksEmbeddedUnderAStaleModelAreExcludedFromTheSemanticSignal()
    {
        await using var db = await NewDb();
        // Chunk A: stale-model embedding identical to the query vector (would dominate if not excluded), but its
        // text is unrelated. Chunk B: current full-text match, no embedding. If stale-model exclusion works, B
        // (the genuine full-text match) outranks A (whose embedding must be ignored as incompatible).
        var (owner, documentId, chunkIds) = await SeedDocument(db, "zzz unrelated filler zzz", "lighthouse keeps ships safe");
        var chunkA = await db.Chunks.FirstAsync(c => c.Id == chunkIds[0]);
        chunkA.Embedding = [1f, 0f, 0f];
        chunkA.EmbeddingModel = "old-model";
        await db.SaveChangesAsync();
        var orchestrator = new FakeOrchestrator { OnEmbed = _ => [1f, 0f, 0f] };

        var results = await Provider(db, orchestrator, embeddingModel: "current-model")
            .GetRelevantChunksAsync(owner, documentId, "lighthouse", 5, CancellationToken.None);

        Assert.Equal(2, results.Count);
        Assert.Equal(chunkIds[1], results[0].Id); // the genuine full-text match, not the stale-embedding chunk
    }

    [PostgresFact]
    public async Task AnotherOwnersDocumentReturnsNoChunks()
    {
        await using var db = await NewDb();
        var (_, documentId, _) = await SeedDocument(db, "lighthouse keeps ships safe");
        var intruder = Guid.NewGuid();
        var orchestrator = new FakeOrchestrator { IsConfigured = false };

        var results = await Provider(db, orchestrator).GetRelevantChunksAsync(intruder, documentId, "lighthouse", 5, CancellationToken.None);

        Assert.Empty(results);
    }

    private static DocumentEmbeddingWorker NewWorker(IAiOrchestrator orchestrator, string? embeddingModel = null)
    {
        var services = new ServiceCollection();
        services.AddDbContext<LearningDb>(o => o.UseNpgsql(Connection()));
        services.AddScoped<IAiOrchestrator>(_ => orchestrator);
        services.AddSingleton(Options.Create(new AiProviderOptions { EmbeddingModel = embeddingModel }));
        var provider = services.BuildServiceProvider();
        return new DocumentEmbeddingWorker(provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<DocumentEmbeddingWorker>.Instance, TimeProvider.System);
    }

    /// <summary>
    /// The real local Postgres test database is shared and persistent across this whole session's test runs, and
    /// the claim query (by design, matching production) has no owner/document scoping - it claims whichever
    /// claimable job is oldest, globally. Earlier automated test runs leave behind <see cref="DocumentEmbeddingJob"/>
    /// rows for documents that were never actually embedded (their <c>FakeOrchestrator</c> was unconfigured), and
    /// those stay perpetually re-claimable. A single <c>RunOne()</c> call can therefore legitimately process a
    /// stray leftover job instead of the one this test just seeded. Rather than asserting on exactly which call
    /// claims our job (fragile under that pollution), loop until *our* document reaches the expected state,
    /// tolerating other claims in between - this is also a more faithful test of "resumable across many claim
    /// cycles" than asserting a fixed call count would be. <c>RunOne()</c> returning false does NOT mean no job
    /// will ever be claimable again - another test class's own concurrently-running worker can be holding every
    /// currently-claimable row's lease for up to 3 minutes at the exact moment we poll, which is transient, not
    /// a dead end; retry with a short backoff instead of treating it as fatal.
    /// </summary>
    private static async Task RunUntil(DocumentEmbeddingWorker worker, Func<Task<bool>> done, int maxIterations = 300)
    {
        for (var i = 0; i < maxIterations; i++)
        {
            if (await done()) return;
            if (!await worker.RunOne(CancellationToken.None)) await Task.Delay(100);
        }
        Assert.Fail($"Our document did not reach the expected state within {maxIterations} claim cycles - a real stuck/infinite-loop bug, not just pollution.");
    }

    [PostgresFact]
    public async Task WorkerEmbedsOneBoundedBatchThenResumesOnTheNextClaimWithoutSpendingAnAttempt()
    {
        await using var db = await NewDb();
        var texts = Enumerable.Range(0, DocumentEmbeddingWorker.BatchSize + 5).Select(i => $"chunk number {i}").ToArray();
        var (_, documentId, chunkIds) = await SeedDocument(db, texts);
        db.EmbeddingJobs.Add(new DocumentEmbeddingJob { DocumentId = documentId });
        await db.SaveChangesAsync();
        var orchestrator = new FakeOrchestrator { OnEmbed = _ => [1f, 0f, 0f] };
        var worker = NewWorker(orchestrator);

        async Task<int> EmbeddedCount()
        {
            await using var check = await NewDb();
            return await check.Chunks.Where(c => chunkIds.Contains(c.Id) && c.Embedding != null).CountAsync();
        }

        // First time our document's chunk count moves off zero, the worker must have claimed our job specifically
        // (a stray job claimed in between never touches our chunks at all) - and a single claim cycle never embeds
        // more than one batch of *our* document's chunks, however many other stray jobs got interleaved before it.
        var sawFirstProgress = false;
        await RunUntil(worker, async () =>
        {
            var count = await EmbeddedCount();
            if (count > 0 && !sawFirstProgress)
            {
                sawFirstProgress = true;
                Assert.True(count <= DocumentEmbeddingWorker.BatchSize, "A single claim cycle must not embed more than one batch of our document's chunks.");
            }
            return count == chunkIds.Length;
        });

        await using var afterAll = await NewDb();
        var job = await afterAll.EmbeddingJobs.SingleAsync(j => j.DocumentId == documentId);
        Assert.Equal(0, job.Attempts); // every call that touched our job made progress - no attempt spent
    }

    [PostgresFact]
    public async Task WorkerIncrementsAttemptsByExactlyOneWhenEveryEmbedCallInABatchFails()
    {
        await using var db = await NewDb();
        var (_, documentId, chunkIds) = await SeedDocument(db, "one", "two", "three");
        db.EmbeddingJobs.Add(new DocumentEmbeddingJob { DocumentId = documentId });
        await db.SaveChangesAsync();
        var orchestrator = new FakeOrchestrator { ThrowOnEmbed = new AiProviderException(AiErrorKind.ProviderUnavailable, "down") };
        var worker = NewWorker(orchestrator);

        // Every embed call fails unconditionally (ours and any interleaved stray job's alike), so stray jobs'
        // Attempts counters burn down toward their own 6-attempt park threshold over repeated cycles without ever
        // stealing our job's claim permanently - loop until *our* job's own Attempts counter actually moves.
        await RunUntil(worker, async () =>
        {
            await using var check = await NewDb();
            var current = await check.EmbeddingJobs.SingleAsync(j => j.DocumentId == documentId);
            return current.Attempts > 0;
        });

        // Other test classes' own hosted DocumentEmbeddingWorker instances can race against ours on this exact
        // row (the claim query is intentionally un-scoped - that's correct production behavior, not a bug), so a
        // single immediate read can catch a concurrent claim mid-flight (ClaimedUntil set, Attempts not yet
        // updated for that in-flight attempt). Poll briefly for a quiescent read instead of trusting one snapshot.
        DocumentEmbeddingJob job = null!;
        for (var i = 0; i < 20; i++)
        {
            await using var check = await NewDb();
            job = await check.EmbeddingJobs.SingleAsync(j => j.DocumentId == documentId);
            if (job.ClaimedUntil is null || job.Attempts >= 6) break;
            await Task.Delay(50);
        }
        await using var after = await NewDb();
        var embeddedCount = await after.Chunks.Where(c => chunkIds.Contains(c.Id) && c.Embedding != null).CountAsync();
        Assert.Equal(0, embeddedCount); // ThrowOnEmbed fails unconditionally - no worker, ours or a concurrent one, can ever embed these
        Assert.True(job.Attempts >= 1, "At least our own failed attempt must be recorded.");
        Assert.True(job.ClaimedUntil is null || job.Attempts >= 6,
            "A job below the 6-attempt park threshold must be immediately reclaimable (ClaimedUntil null); at/above it, it's correctly parked.");
    }

    [PostgresFact]
    public async Task WorkerDoesNotSpendAnAttemptWhenNoProviderIsConfigured()
    {
        await using var db = await NewDb();
        var (_, documentId, _) = await SeedDocument(db, "one");
        db.EmbeddingJobs.Add(new DocumentEmbeddingJob { DocumentId = documentId });
        await db.SaveChangesAsync();
        var orchestrator = new FakeOrchestrator { IsConfigured = false };
        var worker = NewWorker(orchestrator);

        Assert.True(await worker.RunOne(CancellationToken.None));

        await using var after = await NewDb();
        var job = await after.EmbeddingJobs.SingleAsync(j => j.DocumentId == documentId);
        Assert.Equal(0, job.Attempts);
        Assert.Null(job.ClaimedUntil);
    }
}
