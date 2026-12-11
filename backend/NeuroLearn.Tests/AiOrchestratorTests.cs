using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NeuroLearn.Application;
using NeuroLearn.Infrastructure;
using Npgsql;
using Xunit;

namespace NeuroLearn.Tests;

/// <summary>
/// Orchestrator tests use deterministic in-memory <see cref="FakeAiProvider"/> doubles — never a real provider —
/// so retry/fallback/cap logic is verified without any network call. They touch Postgres only because usage
/// tracking (<c>AiRequests</c>) does; skip like the rest of <see cref="PostgresTests"/> when unconfigured.
/// </summary>
public sealed class AiOrchestratorTests
{
    private sealed class FakeAiProvider : IAiProvider, IAiProviderAvailability
    {
        public required string Name { get; init; }
        public bool SupportsStreaming { get; init; } = true;
        public bool SupportsEmbeddings { get; init; }
        public bool IsConfigured { get; init; } = true;
        public int CallCount;
        public Func<int, AiResponse>? OnGenerate;
        public Func<int, AiProviderException>? ThrowOn;

        public Task<AiResponse> GenerateAsync(AiSettings settings, AiPrompt prompt, CancellationToken ct)
        {
            CallCount++;
            var failure = ThrowOn?.Invoke(CallCount);
            if (failure is not null) throw failure;
            return Task.FromResult(OnGenerate?.Invoke(CallCount) ?? new AiResponse("{\"text\":\"ok\"}", 10, 5));
        }

        public async IAsyncEnumerable<AiStreamChunk> StreamAsync(AiSettings settings, AiPrompt prompt, [EnumeratorCancellation] CancellationToken ct)
        {
            var response = await GenerateAsync(settings, prompt, ct);
            yield return new AiStreamChunk(response.Json, true, response.InputTokens, response.OutputTokens);
        }

        public Task<float[]> EmbedAsync(AiSettings settings, string text, CancellationToken ct)
        {
            CallCount++;
            var failure = ThrowOn?.Invoke(CallCount);
            if (failure is not null) throw failure;
            return Task.FromResult(new[] { 0.1f, 0.2f });
        }
    }

    private static async Task<(LearningDb Db, Guid Owner)> NewDb()
    {
        var connection = Environment.GetEnvironmentVariable("NEUROLEARN_TEST_POSTGRES")!;
        if (!(new NpgsqlConnectionStringBuilder(connection).Database?.EndsWith("_test", StringComparison.Ordinal) ?? false))
            throw new InvalidOperationException("Refusing integration writes to a database not ending in _test.");
        var db = new LearningDb(new DbContextOptionsBuilder<LearningDb>().UseNpgsql(connection).Options);
        await db.Database.MigrateAsync();
        var owner = Guid.NewGuid();
        db.Users.Add(new User
        {
            Id = owner, UserName = $"ai-test-{owner:N}", NormalizedUserName = $"AI-TEST-{owner:N}".ToUpperInvariant(),
            Email = $"{owner:N}@test.local", NormalizedEmail = $"{owner:N}@TEST.LOCAL".ToUpperInvariant(),
        });
        await db.SaveChangesAsync();
        return (db, owner);
    }

    private static AiOrchestrator NewOrchestrator(LearningDb db, IEnumerable<IAiProvider> providers, AiProviderOptions? options = null) =>
        new(providers, Options.Create(options ?? new AiProviderOptions { MaxRetries = 1, TimeoutSeconds = 30 }), db, TimeProvider.System);

    private static AiPrompt Prompt() => new("Help the learner.", "What is a derivative?", [], "none");

    [PostgresFact]
    public async Task UnconfiguredOrchestratorThrowsImmediatelyWithoutAnyProviderCallOrUsageRow()
    {
        var (db, owner) = await NewDb();
        var gemini = new FakeAiProvider { Name = "gemini", IsConfigured = false };
        var orchestrator = NewOrchestrator(db, [gemini]);

        var ex = await Assert.ThrowsAsync<AiProviderException>(() => orchestrator.GenerateAsync(owner, Prompt(), CancellationToken.None));

        Assert.Equal(AiErrorKind.ProviderUnavailable, ex.Kind);
        Assert.Equal(0, gemini.CallCount);
        Assert.Empty(await db.AiRequests.Where(r => r.OwnerId == owner).ToListAsync());
    }

    [PostgresFact]
    public async Task RetriesBoundedlyThenFallsBackOnRateLimitedAndRecordsSucceededUsage()
    {
        var (db, owner) = await NewDb();
        var gemini = new FakeAiProvider { Name = "gemini", ThrowOn = _ => new AiProviderException(AiErrorKind.RateLimited, "busy") };
        var fallback = new FakeAiProvider { Name = "openrouter", OnGenerate = _ => new AiResponse("{\"text\":\"fallback ok\"}", 3, 2) };
        var orchestrator = NewOrchestrator(db, [gemini, fallback], new AiProviderOptions { MaxRetries = 1, TimeoutSeconds = 30 });

        var result = await orchestrator.GenerateAsync(owner, Prompt(), CancellationToken.None);

        Assert.Equal("{\"text\":\"fallback ok\"}", result.Json);
        Assert.Equal(2, gemini.CallCount); // initial attempt + exactly one bounded retry
        Assert.Equal(1, fallback.CallCount);
        var row = Assert.Single(await db.AiRequests.Where(r => r.OwnerId == owner).ToListAsync());
        Assert.Equal("succeeded", row.Status);
        Assert.Equal("openrouter", row.Provider);
    }

    [PostgresFact]
    public async Task NeverRetriesUnauthorizedOrInvalidRequestAndMovesToNextProviderImmediately()
    {
        var (db, owner) = await NewDb();
        var gemini = new FakeAiProvider { Name = "gemini", ThrowOn = _ => new AiProviderException(AiErrorKind.Unauthorized, "bad key") };
        var fallback = new FakeAiProvider { Name = "openrouter" };
        var orchestrator = NewOrchestrator(db, [gemini, fallback], new AiProviderOptions { MaxRetries = 3, TimeoutSeconds = 30 });

        await orchestrator.GenerateAsync(owner, Prompt(), CancellationToken.None);

        Assert.Equal(1, gemini.CallCount);
        Assert.Equal(1, fallback.CallCount);
    }

    [PostgresFact]
    public async Task RecordsFailedStatusWhenEveryConfiguredProviderIsExhausted()
    {
        var (db, owner) = await NewDb();
        var gemini = new FakeAiProvider { Name = "gemini", ThrowOn = _ => new AiProviderException(AiErrorKind.ProviderUnavailable, "down") };
        var orchestrator = NewOrchestrator(db, [gemini], new AiProviderOptions { MaxRetries = 1, TimeoutSeconds = 30 });

        var ex = await Assert.ThrowsAsync<AiProviderException>(() => orchestrator.GenerateAsync(owner, Prompt(), CancellationToken.None));

        Assert.Equal(AiErrorKind.ProviderUnavailable, ex.Kind);
        var row = Assert.Single(await db.AiRequests.Where(r => r.OwnerId == owner).ToListAsync());
        Assert.Equal("failed:ProviderUnavailable", row.Status);
    }

    [PostgresFact]
    public async Task DailyCapBlocksTheRequestAfterTheConfiguredLimitWithoutCallingAnyProvider()
    {
        var (db, owner) = await NewDb();
        var gemini = new FakeAiProvider { Name = "gemini" };
        var orchestrator = NewOrchestrator(db, [gemini], new AiProviderOptions { MaxRetries = 0, TimeoutSeconds = 30, DailyRequestLimitPerUser = 2 });

        await orchestrator.GenerateAsync(owner, Prompt(), CancellationToken.None);
        await orchestrator.GenerateAsync(owner, Prompt(), CancellationToken.None);
        var ex = await Assert.ThrowsAsync<AiProviderException>(() => orchestrator.GenerateAsync(owner, Prompt(), CancellationToken.None));

        Assert.Equal(AiErrorKind.RateLimited, ex.Kind);
        Assert.Equal(2, gemini.CallCount);
    }

    [PostgresFact]
    public async Task EmbedSkipsProvidersThatDoNotSupportEmbeddings()
    {
        var (db, owner) = await NewDb();
        var openrouter = new FakeAiProvider { Name = "openrouter", SupportsEmbeddings = false };
        var gemini = new FakeAiProvider { Name = "gemini", SupportsEmbeddings = true };
        var orchestrator = NewOrchestrator(db, [openrouter, gemini], new AiProviderOptions { MaxRetries = 0, TimeoutSeconds = 30 });

        var vector = await orchestrator.EmbedAsync(owner, "hello", CancellationToken.None);

        Assert.NotEmpty(vector);
        Assert.Equal(0, openrouter.CallCount);
        Assert.Equal(1, gemini.CallCount);
    }

    [PostgresFact]
    public async Task StreamYieldsChunksAndRecordsUsageOnFinalChunk()
    {
        var (db, owner) = await NewDb();
        var gemini = new FakeAiProvider { Name = "gemini", OnGenerate = _ => new AiResponse("streamed", 4, 6) };
        var orchestrator = NewOrchestrator(db, [gemini], new AiProviderOptions { MaxRetries = 0, TimeoutSeconds = 30 });

        var chunks = new List<AiStreamChunk>();
        await foreach (var chunk in orchestrator.StreamAsync(owner, Prompt(), CancellationToken.None)) chunks.Add(chunk);

        Assert.Single(chunks);
        Assert.True(chunks[0].IsFinal);
        Assert.Equal("streamed", chunks[0].DeltaText);
        var row = Assert.Single(await db.AiRequests.Where(r => r.OwnerId == owner).ToListAsync());
        Assert.Equal("succeeded", row.Status);
    }
}
