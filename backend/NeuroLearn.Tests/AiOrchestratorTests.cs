using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NeuroLearn.Application;
using NeuroLearn.Domain;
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
        public bool EmitPartial;
        public Func<CancellationToken, Task<AiResponse>>? Pending;

        public Task<AiResponse> GenerateAsync(AiSettings settings, AiPrompt prompt, CancellationToken ct)
        {
            CallCount++;
            if (Pending is not null) return Pending(ct);
            var failure = ThrowOn?.Invoke(CallCount);
            if (failure is not null) throw failure;
            return Task.FromResult(OnGenerate?.Invoke(CallCount) ?? new AiResponse("{\"text\":\"ok\"}", 10, 5));
        }

        public async IAsyncEnumerable<AiStreamChunk> StreamAsync(AiSettings settings, AiPrompt prompt, [EnumeratorCancellation] CancellationToken ct)
        {
            if (EmitPartial) yield return new AiStreamChunk("partial", false, 7, 1);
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
        await db.PrepareAsync();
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
        var groq = new FakeAiProvider { Name = "groq", IsConfigured = false };
        var orchestrator = NewOrchestrator(db, [groq]);

        var ex = await Assert.ThrowsAsync<AiProviderException>(() => orchestrator.GenerateAsync(owner, Prompt(), CancellationToken.None));

        Assert.Equal(AiErrorKind.ProviderUnavailable, ex.Kind);
        Assert.Equal(0, groq.CallCount);
        Assert.Empty(await db.AiRequests.Where(r => r.OwnerId == owner).ToListAsync());
    }

    [PostgresFact]
    public async Task RetriesBoundedlyThenFallsBackOnRateLimitedAndRecordsSucceededUsage()
    {
        var (db, owner) = await NewDb();
        var groq = new FakeAiProvider { Name = "groq", ThrowOn = _ => new AiProviderException(AiErrorKind.RateLimited, "busy") };
        var fallback = new FakeAiProvider { Name = "openrouter", OnGenerate = _ => new AiResponse("{\"text\":\"fallback ok\"}", 3, 2) };
        var orchestrator = NewOrchestrator(db, [groq, fallback], new AiProviderOptions { MaxRetries = 1, TimeoutSeconds = 30, Provider = "groq", FallbackProvider = "openrouter" });

        var result = await orchestrator.GenerateAsync(owner, Prompt(), CancellationToken.None);

        Assert.Equal("{\"text\":\"fallback ok\"}", result.Json);
        Assert.Equal(2, groq.CallCount); // initial attempt + exactly one bounded retry
        Assert.Equal(1, fallback.CallCount);
        var row = Assert.Single(await db.AiRequests.Where(r => r.OwnerId == owner).ToListAsync());
        Assert.Equal("succeeded", row.Status);
        Assert.Equal("openrouter", row.Provider);
        Assert.True(row.ElapsedMs >= 0);
        Assert.Equal(3, row.InputTokens);
        Assert.Equal(2, row.OutputTokens);
    }

    [PostgresFact]
    public async Task NeverRetriesUnauthorizedOrInvalidRequestAndMovesToNextProviderImmediately()
    {
        var (db, owner) = await NewDb();
        var groq = new FakeAiProvider { Name = "groq", ThrowOn = _ => new AiProviderException(AiErrorKind.Unauthorized, "bad key") };
        var fallback = new FakeAiProvider { Name = "openrouter" };
        var orchestrator = NewOrchestrator(db, [groq, fallback], new AiProviderOptions { MaxRetries = 3, TimeoutSeconds = 30, Provider = "groq", FallbackProvider = "openrouter" });

        await orchestrator.GenerateAsync(owner, Prompt(), CancellationToken.None);

        Assert.Equal(1, groq.CallCount);
        Assert.Equal(1, fallback.CallCount);
    }

    [PostgresFact]
    public async Task RecordsFailedStatusWhenEveryConfiguredProviderIsExhausted()
    {
        var (db, owner) = await NewDb();
        var groq = new FakeAiProvider { Name = "groq", ThrowOn = _ => new AiProviderException(AiErrorKind.ProviderUnavailable, "down") };
        var orchestrator = NewOrchestrator(db, [groq], new AiProviderOptions { MaxRetries = 1, TimeoutSeconds = 30 });

        var ex = await Assert.ThrowsAsync<AiProviderException>(() => orchestrator.GenerateAsync(owner, Prompt(), CancellationToken.None));

        Assert.Equal(AiErrorKind.ProviderUnavailable, ex.Kind);
        var row = Assert.Single(await db.AiRequests.Where(r => r.OwnerId == owner).ToListAsync());
        Assert.Equal("failed:ProviderUnavailable", row.Status);
    }

    [PostgresFact]
    public async Task DailyCapBlocksTheRequestAfterTheConfiguredLimitWithoutCallingAnyProvider()
    {
        var (db, owner) = await NewDb();
        var groq = new FakeAiProvider { Name = "groq" };
        var orchestrator = NewOrchestrator(db, [groq], new AiProviderOptions { MaxRetries = 0, TimeoutSeconds = 30, DailyRequestLimitPerUser = 2 });

        await orchestrator.GenerateAsync(owner, Prompt(), CancellationToken.None);
        await orchestrator.GenerateAsync(owner, Prompt(), CancellationToken.None);
        var ex = await Assert.ThrowsAsync<AiProviderException>(() => orchestrator.GenerateAsync(owner, Prompt(), CancellationToken.None));

        Assert.Equal(AiErrorKind.RateLimited, ex.Kind);
        Assert.Equal(2, groq.CallCount);
    }

    [PostgresFact]
    public async Task EmbedSkipsProvidersThatDoNotSupportEmbeddings()
    {
        var (db, owner) = await NewDb();
        var openrouter = new FakeAiProvider { Name = "openrouter", SupportsEmbeddings = false };
        var gemini = new FakeAiProvider { Name = "gemini", SupportsEmbeddings = true };
        var orchestrator = NewOrchestrator(db, [openrouter, gemini], new AiProviderOptions { MaxRetries = 0, TimeoutSeconds = 30, EnableGemini = true });

        var vector = await orchestrator.EmbedAsync(owner, "hello", CancellationToken.None);

        Assert.NotEmpty(vector);
        Assert.Equal(0, openrouter.CallCount);
        Assert.Equal(1, gemini.CallCount);
    }

    [PostgresFact]
    public async Task StreamYieldsChunksAndRecordsUsageOnFinalChunk()
    {
        var (db, owner) = await NewDb();
        var groq = new FakeAiProvider { Name = "groq", OnGenerate = _ => new AiResponse("streamed", 4, 6) };
        var orchestrator = NewOrchestrator(db, [groq], new AiProviderOptions { MaxRetries = 0, TimeoutSeconds = 30 });

        var chunks = new List<AiStreamChunk>();
        await foreach (var chunk in orchestrator.StreamAsync(owner, Prompt(), CancellationToken.None)) chunks.Add(chunk);

        Assert.Single(chunks);
        Assert.True(chunks[0].IsFinal);
        Assert.Equal("streamed", chunks[0].DeltaText);
        var row = Assert.Single(await db.AiRequests.Where(r => r.OwnerId == owner).ToListAsync());
        Assert.Equal("succeeded", row.Status);
    }
    [PostgresFact]
    public async Task GeminiIsExcludedByDefaultAndOnlyTriedWhenExplicitlyEnabled()
    {
        var (db, owner) = await NewDb();
        var openrouter = new FakeAiProvider { Name = "openrouter" };
        var gemini = new FakeAiProvider { Name = "gemini" };
        var orchestrator = NewOrchestrator(db, [openrouter, gemini], new AiProviderOptions { MaxRetries = 0, TimeoutSeconds = 30 });

        await orchestrator.GenerateAsync(owner, Prompt(), CancellationToken.None);
        Assert.Equal(1, openrouter.CallCount);
        Assert.Equal(0, gemini.CallCount);

        openrouter.ThrowOn = _ => new AiProviderException(AiErrorKind.ProviderUnavailable, "down");
        var ex = await Assert.ThrowsAsync<AiProviderException>(() => orchestrator.GenerateAsync(owner, Prompt(), CancellationToken.None));
        Assert.Equal(AiErrorKind.ProviderUnavailable, ex.Kind);
        Assert.Equal(0, gemini.CallCount); // disabled Gemini is never called, even as a fallback

        var enabled = NewOrchestrator(db, [openrouter, gemini], new AiProviderOptions { MaxRetries = 0, TimeoutSeconds = 30, EnableGemini = true });
        var result = await enabled.GenerateAsync(owner, Prompt(), CancellationToken.None);
        Assert.Equal("{\"text\":\"ok\"}", result.Json);
        Assert.Equal(1, gemini.CallCount);
    }

    [PostgresFact]
    public async Task FallbackIsTriedOnlyAfterPrimaryExhaustsItsRetries()
    {
        var (db, owner) = await NewDb();
        var calls = new List<string>();
        var groq = new FakeAiProvider { Name = "groq", ThrowOn = _ => { calls.Add("groq"); return new AiProviderException(AiErrorKind.RateLimited, "busy"); } };
        var openrouter = new FakeAiProvider { Name = "openrouter", OnGenerate = _ => { calls.Add("openrouter"); return new AiResponse("{\"text\":\"ok\"}", 2, 2); } };
        var orchestrator = NewOrchestrator(db, [openrouter, groq], new AiProviderOptions { MaxRetries = 0, TimeoutSeconds = 30, Provider = "groq", FallbackProvider = "openrouter" });

        var result = await orchestrator.GenerateAsync(owner, Prompt(), CancellationToken.None);

        Assert.Equal("{\"text\":\"ok\"}", result.Json);
        Assert.Equal(["groq", "openrouter"], calls);
    }
    [PostgresFact]
    public async Task AttemptTimeoutCancelsProviderAndAllowsFallbackBeforeStreamStarts()
    {
        var (db, owner) = await NewDb();
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var primary = new FakeAiProvider { Name = "groq", Pending = async ct =>
        {
            try { await Task.Delay(Timeout.Infinite, ct); }
            finally { if (ct.IsCancellationRequested) cancelled.TrySetResult(); }
            throw new InvalidOperationException();
        } };
        var fallback = new FakeAiProvider { Name = "openrouter", SupportsStreaming = false };
        var ai = NewOrchestrator(db, [fallback, primary], new AiProviderOptions { MaxRetries = 0, TimeoutSeconds = 1 });
        var chunks = new List<AiStreamChunk>();
        await foreach (var chunk in ai.StreamAsync(owner, Prompt(), default)) chunks.Add(chunk);
        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.True(Assert.Single(chunks).IsFinal);
        Assert.Equal(1, primary.CallCount);
        Assert.Equal(1, fallback.CallCount);
        var row = await db.AiRequests.SingleAsync(r => r.OwnerId == owner);
        Assert.Equal("openrouter", row.Provider);
        Assert.True(row.ElapsedMs > 0);
    }

    [PostgresFact]
    public async Task PartialStreamFailureDoesNotRetryOrReplayOnFallback()
    {
        var (db, owner) = await NewDb();
        var primary = new FakeAiProvider { Name = "groq", EmitPartial = true,
            ThrowOn = _ => new AiProviderException(AiErrorKind.Timeout, "timeout") };
        var fallback = new FakeAiProvider { Name = "openrouter" };
        var ai = NewOrchestrator(db, [fallback, primary]);
        await using var reader = ai.StreamAsync(owner, Prompt(), default).GetAsyncEnumerator();
        Assert.True(await reader.MoveNextAsync());
        Assert.Equal("partial", reader.Current.DeltaText);
        await Assert.ThrowsAsync<AiProviderException>(() => reader.MoveNextAsync().AsTask());
        Assert.Equal(1, primary.CallCount);
        Assert.Equal(0, fallback.CallCount);
        var row = await db.AiRequests.SingleAsync(r => r.OwnerId == owner);
        Assert.Equal("failed:Timeout", row.Status);
        Assert.Equal(7, row.InputTokens);
        Assert.True(row.ElapsedMs >= 0);
    }

    [PostgresFact]
    public async Task ConcurrentDuplicateIsRejectedAndCancellationReleasesReservation()
    {
        var (db, owner) = await NewDb();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var primary = new FakeAiProvider { Name = "groq", Pending = async ct =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException();
        } };
        var fallback = new FakeAiProvider { Name = "openrouter" };
        var ai = NewOrchestrator(db, [primary, fallback]);
        using var caller = new CancellationTokenSource();
        var first = ai.GenerateAsync(owner, Prompt(), caller.Token);
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var duplicate = await Assert.ThrowsAsync<AiProviderException>(() => ai.GenerateAsync(owner, Prompt(), default));
            Assert.Equal(AiErrorKind.RateLimited, duplicate.Kind);
        }
        finally { caller.Cancel(); }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.Equal(1, primary.CallCount);
        Assert.Equal(0, fallback.CallCount);
        Assert.Equal("cancelled", (await db.AiRequests.SingleAsync(r => r.OwnerId == owner)).Status);
        primary.Pending = null;
        await ai.GenerateAsync(owner, Prompt(), default);
        Assert.Equal(2, primary.CallCount);
    }

    private sealed class ManualClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [PostgresFact]
    public async Task CircuitIsSharedAcrossScopesAndSuccessfulProbeClosesIt()
    {
        var (db, owner) = await NewDb();
        var clock = new ManualClock(DateTimeOffset.UtcNow);
        var breaker = new AiCircuitBreaker(clock);
        var primary = new FakeAiProvider { Name = "groq",
            ThrowOn = _ => new AiProviderException(AiErrorKind.ProviderUnavailable, "down") };
        var fallback = new FakeAiProvider { Name = "openrouter" };
        var options = Options.Create(new AiProviderOptions { MaxRetries = 0, CircuitBreakerFailureThreshold = 1 });
        AiOrchestrator Scope() => new([fallback, primary], options, db, clock, breaker);
        await Scope().GenerateAsync(owner, Prompt(), default);
        Assert.Equal("open", breaker.GetStatus("groq").State);
        await Scope().GenerateAsync(owner, Prompt(), default);
        Assert.Equal(1, primary.CallCount);
        Assert.Equal(2, fallback.CallCount);
        clock.Now = clock.Now.AddMinutes(2);
        primary.ThrowOn = null;
        Assert.Equal("half-open", breaker.GetStatus("groq").State);
        await Scope().GenerateAsync(owner, Prompt(), default);
        Assert.Equal(2, primary.CallCount);
        Assert.Equal("closed", breaker.GetStatus("groq").State);
    }

    [PostgresFact]
    public async Task GlobalLimitIncludesOtherUsersAndResetsAtUtcMidnight()
    {
        var (db, owner) = await NewDb();
        var (otherDb, other) = await NewDb();
        await otherDb.DisposeAsync();
        // Use historical days so unrelated live-clock workers can't consume our test budget.
        var start = DateTimeOffset.UnixEpoch.AddDays(Random.Shared.Next(1, 10000));
        var clock = new ManualClock(start);
        var count = await db.AiRequests.CountAsync(r => r.CreatedAt >= start && r.CreatedAt < start.AddDays(1));
        var primary = new FakeAiProvider { Name = "groq" };
        var options = Options.Create(new AiProviderOptions { DailyRequestLimitGlobal = count + 1 });
        var ai = new AiOrchestrator([primary], options, db, clock);
        await ai.GenerateAsync(owner, Prompt(), default);
        var error = await Assert.ThrowsAsync<AiProviderException>(() => ai.GenerateAsync(other, Prompt(), default));
        Assert.Equal(AiErrorKind.RateLimited, error.Kind);
        Assert.Equal(1, primary.CallCount);
        clock.Now = start.AddDays(1);
        while (await db.AiRequests.AnyAsync(r => r.CreatedAt >= clock.Now && r.CreatedAt < clock.Now.AddDays(1)))
            clock.Now = clock.Now.AddDays(1);
        await ai.GenerateAsync(other, Prompt(), default);
        Assert.Equal(2, primary.CallCount);
    }

    [PostgresFact]
    public async Task PlanDailyLimitSettingCapsFreeUsersAndRaisesTheCapForPro()
    {
        var (db, owner) = await NewDb();
        db.Profiles.Add(new UserProfile { UserId = owner, Name = "Fictional Learner", Goal = "" });
        var original = await db.PlatformSettings.AsNoTracking()
            .Where(s => s.Key == AiOrchestrator.FreePlanDailyLimitKey || s.Key == AiOrchestrator.ProPlanDailyLimitKey)
            .ToDictionaryAsync(s => s.Key, s => s.Value);
        try
        {
            foreach (var (key, value) in new[] { (AiOrchestrator.FreePlanDailyLimitKey, "1"), (AiOrchestrator.ProPlanDailyLimitKey, "3") })
            {
                var existing = await db.PlatformSettings.SingleOrDefaultAsync(s => s.Key == key);
                if (existing is null) db.PlatformSettings.Add(new PlatformSetting { Key = key, Value = value });
                else existing.Value = value;
            }
            await db.SaveChangesAsync();
            var groq = new FakeAiProvider { Name = "groq" };
            var orchestrator = NewOrchestrator(db, [groq], new AiProviderOptions { MaxRetries = 0, TimeoutSeconds = 30, DailyRequestLimitPerUser = 0 });

            await orchestrator.GenerateAsync(owner, Prompt(), CancellationToken.None);
            var freeCap = await Assert.ThrowsAsync<AiProviderException>(() => orchestrator.GenerateAsync(owner, Prompt(), CancellationToken.None));
            Assert.Equal(AiErrorKind.RateLimited, freeCap.Kind);
            Assert.Equal(1, groq.CallCount);

            var profile = await db.Profiles.SingleAsync(p => p.UserId == owner);
            profile.Plan = PlanTier.Pro;
            await db.SaveChangesAsync();
            await orchestrator.GenerateAsync(owner, Prompt(), CancellationToken.None);
            await orchestrator.GenerateAsync(owner, Prompt(), CancellationToken.None);
            var proCap = await Assert.ThrowsAsync<AiProviderException>(() => orchestrator.GenerateAsync(owner, Prompt(), CancellationToken.None));
            Assert.Equal(AiErrorKind.RateLimited, proCap.Kind);
            Assert.Equal(3, groq.CallCount);
        }
        finally
        {
            // Restore the shared test database's platform settings so other tests see the documented defaults.
            foreach (var key in new[] { AiOrchestrator.FreePlanDailyLimitKey, AiOrchestrator.ProPlanDailyLimitKey })
            {
                var row = await db.PlatformSettings.SingleOrDefaultAsync(s => s.Key == key);
                if (original.TryGetValue(key, out var previous)) { if (row is not null) row.Value = previous; }
                else if (row is not null) db.PlatformSettings.Remove(row);
            }
            await db.SaveChangesAsync();
        }
    }
}
