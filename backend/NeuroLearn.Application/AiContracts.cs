using System.Text.Json.Nodes;
using NeuroLearn.Domain;

namespace NeuroLearn.Application;

public record AiSettings(string Provider, string Model, int TimeoutSeconds, int MaxRetries);
public sealed class AiProviderOptions
{
    public string? Provider { get; set; }
    public string? Model { get; set; }
    public string? ApiKey { get; set; }
    public int TimeoutSeconds { get; set; } = 30;
    public int MaxRetries { get; set; } = 1;

    /// <summary>Fallback provider name (e.g. "openrouter"), tried when the primary provider fails or isn't configured.</summary>
    public string? FallbackProvider { get; set; }
    public string? FallbackModel { get; set; }
    /// <summary>Gemini is off by default: the configured free-tier key has no funded quota, so it is only registered
    /// as an eligible provider when an operator explicitly opts in (AI__EnableGemini=true).</summary>
    public bool EnableGemini { get; set; }
    /// <summary>Embedding model name for providers that support embeddings (currently only Gemini).</summary>
    public string? EmbeddingModel { get; set; }
    /// <summary>Per-user daily cap on logical AI requests, independent of any provider-side rate limit.</summary>
    public int DailyRequestLimitPerUser { get; set; } = 200;
    /// <summary>Shared UTC-day budget across all users, including in-flight requests.</summary>
    public int DailyRequestLimitGlobal { get; set; } = 1000;
    public int CircuitBreakerFailureThreshold { get; set; } = 3;
    public int CircuitBreakerCooldownSeconds { get; set; } = 60;
}
public record AiSource(Guid Id, string Text);
public record AiPrompt(string Instruction, string UserText, IReadOnlyList<AiSource> UntrustedSources, string SchemaName);
public record AiResponse(string Json, int? InputTokens, int? OutputTokens);

/// <summary>Normalized provider failure categories so orchestration logic never needs to branch on a specific provider's exception types.</summary>
public enum AiErrorKind { Unauthorized, RateLimited, Timeout, InvalidRequest, ProviderUnavailable, Unknown }

public sealed class AiProviderException(AiErrorKind kind, string message, Exception? inner = null) : Exception(message, inner)
{
    public AiErrorKind Kind { get; } = kind;
}

/// <summary>
/// <see cref="Citations"/>/<see cref="FollowUps"/> are null on every ordinary text-delta chunk. A tutor turn may
/// yield one extra trailing chunk after the real provider stream ends - empty <see cref="DeltaText"/>, these two
/// populated - carrying citations resolved by a parallel non-streaming call (see <c>TutorService.ReplyStreamAsync</c>).
/// </summary>
public record AiStreamChunk(string DeltaText, bool IsFinal, int? InputTokens, int? OutputTokens,
    IReadOnlyList<TutorCitation>? Citations = null, IReadOnlyList<string>? FollowUps = null);

/// <summary>
/// Registry of structured-output JSON schemas, keyed by <see cref="AiPrompt.SchemaName"/>. Schemas are stored in
/// plain lowercase-typed JSON Schema form (type/properties/items/required); each <see cref="IAiProvider"/> adapts
/// this into whatever wire format its API expects. Unregistered schema names fall back to plain chat text.
/// </summary>
public interface IAiJsonSchemaRegistry
{
    void Register(string schemaName, JsonNode schema);
    bool TryGet(string schemaName, out JsonNode? schema);
}

public interface IAiProvider
{
    string Name { get; }
    bool SupportsStreaming { get; }
    bool SupportsEmbeddings { get; }
    Task<AiResponse> GenerateAsync(AiSettings settings, AiPrompt prompt, CancellationToken cancellationToken);
    IAsyncEnumerable<AiStreamChunk> StreamAsync(AiSettings settings, AiPrompt prompt, CancellationToken cancellationToken);
    Task<float[]> EmbedAsync(AiSettings settings, string text, CancellationToken cancellationToken);
}

/// <summary>Implemented alongside <see cref="IAiProvider"/> so the orchestrator can skip providers with no credential configured, without the core contract needing to expose credential state.</summary>
public interface IAiProviderAvailability
{
    bool IsConfigured { get; }
}

/// <summary>
/// Resilient, usage-tracked façade in front of one or more <see cref="IAiProvider"/>s. This is what the rest of the
/// backend calls — nothing outside this file and its implementation should talk to a provider directly.
/// </summary>
public interface IAiOrchestrator
{
    /// <summary>True when at least one underlying provider has a non-empty API key configured.</summary>
    bool IsConfigured { get; }
    Task<AiResponse> GenerateAsync(Guid ownerId, AiPrompt prompt, CancellationToken cancellationToken);
    IAsyncEnumerable<AiStreamChunk> StreamAsync(Guid ownerId, AiPrompt prompt, CancellationToken cancellationToken);
    Task<float[]> EmbedAsync(Guid ownerId, string text, CancellationToken cancellationToken);
}

public record TutorCitation(string DocumentId, string ChunkId, string Quote);
public record TutorTurnResult(Guid MessageId, string Reply, IReadOnlyList<TutorCitation> Citations, IReadOnlyList<string> FollowUps);

public interface ITutorService
{
    Task<TutorTurnResult> ReplyAsync(Guid ownerId, Guid conversationId, string message, Guid? conceptId, Guid? documentId, CancellationToken cancellationToken);
    IAsyncEnumerable<AiStreamChunk> ReplyStreamAsync(Guid ownerId, Guid conversationId, string message, Guid? conceptId, Guid? documentId, CancellationToken cancellationToken);
}

/// <summary>
/// Supplies document content for the tutor to ground its answers in. The current implementation
/// (<c>KeywordDocumentContextProvider</c>) is a naive keyword-overlap stopgap; a later RAG task replaces it with
/// real full-text/embedding search behind this same contract, so nothing calling this interface needs to change.
/// </summary>
public interface IDocumentContextProvider
{
    Task<IReadOnlyList<AiSource>> GetRelevantChunksAsync(Guid ownerId, Guid documentId, string query, int maxChunks, CancellationToken cancellationToken);
}
public record DocumentConceptSuggestion(string Name, string Summary);
public record DocumentIntelligenceResult(string Summary, IReadOnlyList<string> Keywords,
    IReadOnlyList<DocumentConceptSuggestion> Concepts, IReadOnlyList<string> PrerequisiteSuggestions);
public interface IDocumentIntelligenceService
{
    Task<DocumentIntelligenceResult> AnalyzeAsync(Guid ownerId, Guid documentId, CancellationToken cancellationToken);
}
public interface IEmbeddingService
{
    Task<float[]> EmbedAsync(string text, CancellationToken cancellationToken);
}
public interface IVectorSearch
{
    Task<IReadOnlyList<AiSource>> SearchAsync(Guid ownerId, Guid documentId, float[] vector, int limit, CancellationToken cancellationToken);
}
/// <summary>
/// <see cref="Difficulty"/> is always what the caller explicitly requested, never AI-inferred — mastery is passed
/// to the generator only as wording-calibration context, not as something that can silently change the stored
/// difficulty. Generation is pure (no DB writes); the caller is responsible for persisting via the normal
/// deterministic validation path (<c>AssessmentService.AddQuestion</c>), same as any manually-created question.
/// </summary>
public record QuizGenerationRequest(Guid SubjectId, Guid ConceptId, Difficulty Difficulty, Guid? DocumentId, int Count);
public interface IQuizGenerationService
{
    Task<IReadOnlyList<QuestionInput>> GenerateAsync(Guid ownerId, QuizGenerationRequest request, CancellationToken cancellationToken);
}
public record FlashcardGenerationRequest(Guid? ConceptId, Guid? DocumentId, int Count);
public interface IFlashcardGenerationService
{
    Task<IReadOnlyList<GeneratedFlashcard>> GenerateAsync(Guid ownerId, FlashcardGenerationRequest request, CancellationToken cancellationToken);
}
public record GeneratedFlashcard(string Front, string Back, Guid? ConceptId, string? SourceReference);
public interface ILearningRecommendationService
{
    Task<IReadOnlyList<LearningRecommendation>> GetAsync(Guid ownerId, Guid? subjectId, CancellationToken cancellationToken);
}

/// <summary>
/// Explains, in natural language, what <see cref="CurriculumService.GetAsync"/>/<c>Recommendations</c> already
/// decided deterministically - never a second opinion that could override a mastery score, recommended action, or
/// prerequisite relationship. Pure (no DB writes beyond what the caller already did).
/// </summary>
public interface IKnowledgeGapExplanationService
{
    Task<string> ExplainAsync(Guid ownerId, Guid? subjectId, CancellationToken cancellationToken);
}

/// <summary>
/// Explains, in natural language, a <see cref="PlanResult"/> that <see cref="PlannerService.Generate"/> already
/// produced and persisted deterministically. Takes the plan as input rather than re-deriving it, so there is no
/// second scheduling decision here - purely a narrative layer on top of an already-final plan.
/// </summary>
public interface IStudyPlanExplanationService
{
    Task<string> ExplainAsync(Guid ownerId, PlanResult plan, CancellationToken cancellationToken);
}
