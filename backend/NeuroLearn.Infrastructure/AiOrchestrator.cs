using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NeuroLearn.Application;
using NeuroLearn.Domain;

namespace NeuroLearn.Infrastructure;

/// <summary>
/// The only thing in the backend that is allowed to call an <see cref="IAiProvider"/> directly. Everything else
/// (tutor, document intelligence, quiz/flashcard generation, recommendations) calls this instead, so retry,
/// fallback, timeout, per-user daily caps, and usage tracking are enforced exactly once, in one place.
/// </summary>
public sealed class AiOrchestrator(IEnumerable<IAiProvider> providers, IOptions<AiProviderOptions> options, LearningDb db, TimeProvider clock)
    : IAiOrchestrator
{
    private readonly IReadOnlyList<IAiProvider> _providers = providers.ToList();

    public bool IsConfigured => _providers.Any(p => (p as IAiProviderAvailability)?.IsConfigured ?? false);

    public async Task<AiResponse> GenerateAsync(Guid ownerId, AiPrompt prompt, CancellationToken cancellationToken)
    {
        EnsureConfigured();
        await EnforceDailyCap(ownerId, cancellationToken);
        AiProviderException? last = null;
        foreach (var provider in ConfiguredProvidersInOrder())
        {
            var settings = SettingsFor(provider);
            for (var attempt = 0; attempt <= options.Value.MaxRetries; attempt++)
            {
                try
                {
                    var result = await provider.GenerateAsync(settings, prompt, cancellationToken);
                    await RecordUsage(ownerId, provider.Name, settings.Model, "succeeded", result.InputTokens, result.OutputTokens, cancellationToken);
                    return result;
                }
                catch (AiProviderException ex) when (ex.Kind is AiErrorKind.Unauthorized or AiErrorKind.InvalidRequest)
                {
                    last = ex;
                    break;
                }
                catch (AiProviderException ex)
                {
                    last = ex;
                    if (attempt < options.Value.MaxRetries) await DelayBackoff(attempt, cancellationToken);
                }
            }
        }
        await RecordUsage(ownerId, "none", "none", $"failed:{last?.Kind}", null, null, cancellationToken);
        throw last ?? Unconfigured();
    }

    public async IAsyncEnumerable<AiStreamChunk> StreamAsync(Guid ownerId, AiPrompt prompt,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        EnsureConfigured();
        await EnforceDailyCap(ownerId, cancellationToken);
        AiProviderException? last = null;

        foreach (var provider in ConfiguredProvidersInOrder())
        {
            var settings = SettingsFor(provider);

            if (!provider.SupportsStreaming)
            {
                AiResponse? result = null;
                try { result = await provider.GenerateAsync(settings, prompt, cancellationToken); }
                catch (AiProviderException ex) { last = ex; }
                if (result is not null)
                {
                    await RecordUsage(ownerId, provider.Name, settings.Model, "succeeded", result.InputTokens, result.OutputTokens, cancellationToken);
                    yield return new AiStreamChunk(result.Json, true, result.InputTokens, result.OutputTokens);
                    yield break;
                }
                continue;
            }

            var enumerator = provider.StreamAsync(settings, prompt, cancellationToken).GetAsyncEnumerator(cancellationToken);
            var started = false;
            int? inputTokens = null, outputTokens = null;
            AiProviderException? streamError = null;
            try
            {
                while (true)
                {
                    bool moved;
                    try { moved = await enumerator.MoveNextAsync(); }
                    catch (AiProviderException ex) { streamError = ex; break; }
                    if (!moved) break;

                    started = true;
                    var chunk = enumerator.Current;
                    inputTokens = chunk.InputTokens ?? inputTokens;
                    outputTokens = chunk.OutputTokens ?? outputTokens;
                    if (chunk.IsFinal)
                        await RecordUsage(ownerId, provider.Name, settings.Model, "succeeded", inputTokens, outputTokens, cancellationToken);
                    yield return chunk;
                    if (chunk.IsFinal) yield break;
                }
            }
            finally
            {
                await enumerator.DisposeAsync();
            }

            if (streamError is not null)
            {
                // A failure before any chunk reached the caller is safe to retry on the next provider. Once
                // content has already been streamed out, falling back would duplicate or corrupt the response,
                // so that case is left to propagate instead.
                if (started) throw streamError;
                last = streamError;
            }
        }

        await RecordUsage(ownerId, "none", "none", $"failed:{last?.Kind}", null, null, cancellationToken);
        throw last ?? Unconfigured();
    }

    public async Task<float[]> EmbedAsync(Guid ownerId, string text, CancellationToken cancellationToken)
    {
        EnsureConfigured();
        await EnforceDailyCap(ownerId, cancellationToken);
        AiProviderException? last = null;
        foreach (var provider in ConfiguredProvidersInOrder().Where(p => p.SupportsEmbeddings))
        {
            var settings = SettingsFor(provider) with { Model = options.Value.EmbeddingModel ?? "gemini-embedding-001" };
            for (var attempt = 0; attempt <= options.Value.MaxRetries; attempt++)
            {
                try
                {
                    var vector = await provider.EmbedAsync(settings, text, cancellationToken);
                    await RecordUsage(ownerId, provider.Name, settings.Model, "succeeded", null, null, cancellationToken);
                    return vector;
                }
                catch (AiProviderException ex) when (ex.Kind is AiErrorKind.Unauthorized or AiErrorKind.InvalidRequest)
                {
                    last = ex;
                    break;
                }
                catch (AiProviderException ex)
                {
                    last = ex;
                    if (attempt < options.Value.MaxRetries) await DelayBackoff(attempt, cancellationToken);
                }
            }
        }
        await RecordUsage(ownerId, "none", "none", $"failed:{last?.Kind}", null, null, cancellationToken);
        throw last ?? new AiProviderException(AiErrorKind.ProviderUnavailable, "No embedding-capable AI provider is configured.");
    }

    private IEnumerable<IAiProvider> ConfiguredProvidersInOrder() =>
        _providers.Where(p => (p as IAiProviderAvailability)?.IsConfigured ?? false);

    private AiSettings SettingsFor(IAiProvider provider) => provider.Name switch
    {
        "gemini" => new AiSettings("gemini", string.IsNullOrWhiteSpace(options.Value.Model) ? "gemini-2.5-flash" : options.Value.Model,
            options.Value.TimeoutSeconds, options.Value.MaxRetries),
        "openrouter" => new AiSettings("openrouter",
            string.IsNullOrWhiteSpace(options.Value.FallbackModel) ? "meta-llama/llama-3.3-70b-instruct:free" : options.Value.FallbackModel,
            options.Value.TimeoutSeconds, options.Value.MaxRetries),
        _ => new AiSettings(provider.Name, options.Value.Model ?? "", options.Value.TimeoutSeconds, options.Value.MaxRetries),
    };

    private void EnsureConfigured()
    {
        if (!IsConfigured) throw Unconfigured();
    }

    private static AiProviderException Unconfigured() =>
        new(AiErrorKind.ProviderUnavailable, "AI provider is not configured. No inference was performed.");

    private async Task EnforceDailyCap(Guid ownerId, CancellationToken ct)
    {
        var limit = options.Value.DailyRequestLimitPerUser;
        if (limit <= 0) return;
        var now = clock.GetUtcNow();
        var since = new DateTimeOffset(now.Year, now.Month, now.Day, 0, 0, 0, TimeSpan.Zero);
        var count = await db.AiRequests.CountAsync(r => r.OwnerId == ownerId && r.CreatedAt >= since, ct);
        if (count >= limit) throw new AiProviderException(AiErrorKind.RateLimited, "Daily AI usage limit reached.");
    }

    private async Task RecordUsage(Guid ownerId, string provider, string model, string status, int? inputTokens, int? outputTokens, CancellationToken ct)
    {
        db.AiRequests.Add(new AiRequest
        {
            OwnerId = ownerId, Provider = provider, Model = model, Status = status,
            InputTokens = inputTokens, OutputTokens = outputTokens,
        });
        await db.SaveChangesAsync(ct);
    }

    private static Task DelayBackoff(int attempt, CancellationToken ct)
    {
        var delay = TimeSpan.FromMilliseconds(200 * Math.Pow(2, attempt)) + TimeSpan.FromMilliseconds(Random.Shared.Next(0, 100));
        return Task.Delay(delay, ct);
    }
}
