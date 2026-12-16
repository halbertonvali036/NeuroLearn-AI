using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Options;
using NeuroLearn.Application;
using NeuroLearn.Domain;

namespace NeuroLearn.Infrastructure;

public sealed class AiOrchestrator(IEnumerable<IAiProvider> providers, IOptions<AiProviderOptions> options,
    LearningDb db, TimeProvider clock, AiCircuitBreaker? breaker = null) : IAiOrchestrator
{
    public const string GroqDefaultModel = "openai/gpt-oss-120b";
    public const string OpenRouterDefaultModel = "recursive/flint-v1.1:free";
    public const string GeminiDefaultModel = "gemini-2.5-flash";
    public const string FreePlanDailyLimitKey = "Plan.Free.DailyAiRequests";
    public const string ProPlanDailyLimitKey = "Plan.Pro.DailyAiRequests";
    public const int FreePlanDefaultDailyLimit = 30;
    public const int ProPlanDefaultDailyLimit = 200;

    private readonly IAiProvider[] _providers = providers.ToArray();
    private readonly AiCircuitBreaker _breaker = breaker ?? new(clock);
    // Independent usage transactions must never flush a feature's tracked changes.
    private readonly DbContextOptions<LearningDb> _dbOptions =
        (DbContextOptions<LearningDb>)db.GetService<IDbContextOptions>();

    public bool IsConfigured => Routes(false).Any();

    public async Task<AiResponse> GenerateAsync(Guid ownerId, AiPrompt prompt, CancellationToken cancellationToken)
    {
        await foreach (var item in Execute(ownerId, prompt, null, false, cancellationToken))
            return new(item.Chunk.DeltaText, item.Chunk.InputTokens, item.Chunk.OutputTokens);
        throw Unavailable();
    }

    public async IAsyncEnumerable<AiStreamChunk> StreamAsync(Guid ownerId, AiPrompt prompt,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var item in Execute(ownerId, prompt, null, true, cancellationToken))
            yield return item.Chunk;
    }

    public async Task<float[]> EmbedAsync(Guid ownerId, string text, CancellationToken cancellationToken)
    {
        await foreach (var item in Execute(ownerId, null, text, false, cancellationToken))
            return item.Vector!;
        throw Unavailable();
    }

    private readonly record struct Result(AiStreamChunk Chunk, float[]? Vector = null);

    private async IAsyncEnumerable<Result> Execute(Guid owner, AiPrompt? prompt, string? text, bool stream,
        [EnumeratorCancellation] CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        await using var usage = new LearningDb(_dbOptions);
        AiRequest? row = null;
        AiProviderException? last = null;
        var emitted = false;
        var saved = false;
        var elapsed = new Stopwatch();
        try
        {
            foreach (var (provider, settings) in Routes(text is not null))
            {
                for (var attempt = 0; attempt <= settings.MaxRetries; attempt++)
                {
                    ct.ThrowIfCancellationRequested();
                    using var lease = _breaker.TryEnter(provider.Name, options.Value);
                    if (lease is null) break;
                    row ??= await Reserve(usage, owner, prompt, text, ct);
                    last = null;
                    elapsed.Start();
                    row.Provider = provider.Name;
                    row.Model = settings.Model;
                    row.InputTokens = row.OutputTokens = null;
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeout.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));
                    await using (var reader = Invoke(provider, settings, prompt, text, stream,
                                     timeout.Token).GetAsyncEnumerator())
                    {
                        while (true)
                        {
                            try
                            {
                                var moved = await reader.MoveNextAsync();
                                timeout.Token.ThrowIfCancellationRequested();
                                if (!moved) throw new AiProviderException(AiErrorKind.ProviderUnavailable, "AI stream ended prematurely.");
                            }
                            catch (Exception error) when (error is AiProviderException or OperationCanceledException
                                or TimeoutException or HttpRequestException or IOException or JsonException)
                            {
                                ct.ThrowIfCancellationRequested();
                                var kind = error switch
                                {
                                    AiProviderException providerError => providerError.Kind,
                                    OperationCanceledException or TimeoutException => AiErrorKind.Timeout,
                                    _ => AiErrorKind.ProviderUnavailable,
                                };
                                last = new AiProviderException(kind, $"AI request failed ({kind}).");
                                lease.Complete(kind);
                                if (emitted) throw last;
                                break;
                            }

                            var chunk = reader.Current.Chunk;
                            row.InputTokens = chunk.InputTokens ?? row.InputTokens;
                            row.OutputTokens = chunk.OutputTokens ?? row.OutputTokens;
                            if (chunk.IsFinal)
                            {
                                lease.Complete(null);
                                row.Status = "succeeded";
                                row.ElapsedMs = (int)Math.Min(int.MaxValue, elapsed.ElapsedMilliseconds);
                                saved = true;
                                await SaveOutcome(usage);
                            }
                            emitted = true;
                            yield return reader.Current;
                            if (chunk.IsFinal) yield break;
                        }
                    }
                    if (last.Kind is not (AiErrorKind.Timeout or AiErrorKind.RateLimited or AiErrorKind.ProviderUnavailable))
                        break;
                    if (attempt < settings.MaxRetries)
                        await Task.Delay((200 << attempt) + Random.Shared.Next(100), ct);
                }
            }
            ct.ThrowIfCancellationRequested();
            throw last ?? Unavailable();
        }
        finally
        {
            if (row is not null && !saved)
            {
                row.Status = ct.IsCancellationRequested || last is null ? "cancelled" : $"failed:{last.Kind}";
                row.ElapsedMs = (int)Math.Min(int.MaxValue, elapsed.ElapsedMilliseconds);
                await SaveOutcome(usage);
            }
        }
    }

    private static async IAsyncEnumerable<Result> Invoke(IAiProvider provider, AiSettings settings,
        AiPrompt? prompt, string? text, bool stream,
        [EnumeratorCancellation] CancellationToken ct)
    {
        if (text is not null)
        {
            var vector = await provider.EmbedAsync(settings, text, ct).WaitAsync(ct);
            if (vector.Length == 0) throw new AiProviderException(AiErrorKind.ProviderUnavailable, "Empty embedding.");
            yield return new(new("", true, null, null), vector);
        }
        else if (stream && provider.SupportsStreaming)
        {
            await foreach (var chunk in provider.StreamAsync(settings, prompt!, ct).WithCancellation(ct))
                yield return new(chunk);
        }
        else
        {
            var result = await provider.GenerateAsync(settings, prompt!, ct).WaitAsync(ct);
            if (string.IsNullOrWhiteSpace(result.Json)) throw new AiProviderException(AiErrorKind.ProviderUnavailable, "Empty AI response.");
            yield return new(new(result.Json, true, result.InputTokens, result.OutputTokens));
        }
    }

    private IEnumerable<(IAiProvider Provider, AiSettings Settings)> Routes(bool embedding)
    {
        var config = options.Value;
        foreach (var name in new[] { "groq", "openrouter", "gemini" })
        {
            if (name == "gemini" && !config.EnableGemini) continue;
            var provider = _providers.FirstOrDefault(p => name.Equals(p.Name, StringComparison.OrdinalIgnoreCase)
                && p is IAiProviderAvailability { IsConfigured: true } && (!embedding || p.SupportsEmbeddings));
            if (provider is null) continue;
            var model = embedding ? config.EmbeddingModel ?? "gemini-embedding-001"
                : name.Equals(config.Provider ?? "groq", StringComparison.OrdinalIgnoreCase) ? config.Model
                : name.Equals(config.FallbackProvider ?? "openrouter", StringComparison.OrdinalIgnoreCase) ? config.FallbackModel
                : null;
            if (string.IsNullOrWhiteSpace(model)) model = DefaultModelFor(name);
            if (!AiFreeModels.Allowed(name, model, embedding)) continue;
            yield return (provider, new(name, model, Math.Clamp(config.TimeoutSeconds, 1, 120), Math.Clamp(config.MaxRetries, 0, 3)));
        }
    }

    public static string DefaultModelFor(string provider) => provider.ToLowerInvariant() switch
    {
        "groq" => GroqDefaultModel,
        "openrouter" => OpenRouterDefaultModel,
        "gemini" => GeminiDefaultModel,
        _ => "",
    };

    private static AiProviderException Unavailable() =>
        new(AiErrorKind.ProviderUnavailable, "No eligible AI provider is available.");

    private async Task<AiRequest> Reserve(LearningDb usage, Guid owner, AiPrompt? prompt, string? text, CancellationToken ct)
    {
        // A short transaction serializes admission across replicas. No lock spans inference.
        var hash = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { owner, prompt, text }));
        var pending = "pending:" + Convert.ToHexString(hash);
        await using var transaction = await usage.BeginLockedTransaction("ai:admission", ct);
        var now = clock.GetUtcNow();
        var start = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero);
        var end = start.AddDays(1);
        var today = usage.AiRequests.Where(r => r.CreatedAt >= start && r.CreatedAt < end);
        // Bound stale reservations after a process crash, including across midnight.
        var cutoff = now.AddMinutes(-30);
        if (await usage.AiRequests.AnyAsync(r => r.OwnerId == owner && r.Status == pending && r.CreatedAt >= cutoff, ct))
            throw new AiProviderException(AiErrorKind.RateLimited, "An identical AI request is already running.");
        if (await today.CountAsync(ct) >= options.Value.DailyRequestLimitGlobal)
            throw new AiProviderException(AiErrorKind.RateLimited, "Daily platform AI usage limit reached.");
        var plan = await usage.Profiles.Where(p => p.UserId == owner).Select(p => p.Plan).SingleOrDefaultAsync(ct);
        var key = plan == PlanTier.Pro ? ProPlanDailyLimitKey : FreePlanDailyLimitKey;
        var configured = await usage.PlatformSettings.Where(s => s.Key == key).Select(s => s.Value).SingleOrDefaultAsync(ct);
        var planLimit = int.TryParse(configured, out var parsed) && parsed >= 0 ? parsed
            : plan == PlanTier.Pro ? ProPlanDefaultDailyLimit : FreePlanDefaultDailyLimit;
        var limit = new[] { planLimit, options.Value.DailyRequestLimitPerUser }.Where(n => n > 0).DefaultIfEmpty().Min();
        if (limit > 0 && await today.CountAsync(r => r.OwnerId == owner, ct) >= limit)
            throw new AiProviderException(AiErrorKind.RateLimited, "Daily AI usage limit reached for your plan.");

        var row = new AiRequest { OwnerId = owner, CreatedAt = now, Status = pending };
        usage.AiRequests.Add(row);
        await usage.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return row;
    }

    private static async Task SaveOutcome(LearningDb usage)
    {
        using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await usage.SaveChangesAsync(cleanup.Token);
    }
}
