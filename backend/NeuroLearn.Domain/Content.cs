namespace NeuroLearn.Domain;

public enum DocumentStatus { Uploaded, Pending, Processing, Completed, Failed }

/// <summary>
/// Separate from <see cref="DocumentStatus"/> (which only tracks text extraction) because intelligence analysis is
/// a second, independent background pipeline that runs after extraction completes and can be unavailable or retried
/// without ever touching the extraction status that other features (sections, tutor grounding) depend on.
/// </summary>
public enum DocumentIntelligenceStatus { NotStarted, Pending, Processing, Completed, Failed, Unavailable }

public sealed class LearningDocument : OwnedRecord
{
    public Guid SubjectId { get; set; }
    public string Name { get; set; } = "";
    public string StorageKey { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long Size { get; set; }
    public DocumentStatus Status { get; set; }
    public string? ErrorCode { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DocumentIntelligenceStatus IntelligenceStatus { get; set; } = DocumentIntelligenceStatus.NotStarted;
    public string? IntelligenceErrorCode { get; set; }
    public string? Summary { get; set; }
    /// <summary>JSON-encoded <c>string[]</c>. Plain text column, not jsonb — never queried, only round-tripped.</summary>
    public string? KeywordsJson { get; set; }
    /// <summary>JSON-encoded <c>DocumentConceptSuggestion[]</c> awaiting student review via the confirm endpoint.</summary>
    public string? SuggestedConceptsJson { get; set; }
    /// <summary>JSON-encoded <c>string[]</c> of AI-guessed prerequisite concept names, not yet resolved to real concepts.</summary>
    public string? SuggestedPrerequisitesJson { get; set; }
}

/// <summary>
/// Durable storage for uploaded document bytes, keyed by <see cref="LearningDocument.StorageKey"/>. Lives in
/// Postgres rather than the local filesystem so uploads survive restarts/redeploys on hosts with no persistent
/// disk (Render's free tier) - the same reasoning that moved ASP.NET Data Protection keys off disk. Bounded by
/// the existing per-file/per-user upload quotas, so this never grows unbounded.
/// </summary>
public sealed class FileBlob
{
    public Guid Id { get; set; }
    public byte[] Data { get; set; } = [];
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class DocumentSection : Record
{
    public Guid DocumentId { get; set; }
    public int Number { get; set; }
    public string Text { get; set; } = "";
}

public sealed class DocumentChunk : Record
{
    public Guid SectionId { get; set; }
    public int Position { get; set; }
    public string Text { get; set; } = "";
    /// <summary>Null until the embedding backfill worker processes this chunk. Stored as a plain Postgres array
    /// column (no pgvector extension available in this environment) — similarity is computed in application code.</summary>
    public float[]? Embedding { get; set; }
    /// <summary>Which embedding model produced <see cref="Embedding"/>, so retrieval can ignore vectors from a
    /// since-changed model instead of comparing incompatible vector spaces.</summary>
    public string? EmbeddingModel { get; set; }
}

public sealed class DocumentConcept
{
    public Guid DocumentId { get; set; }
    public Guid ConceptId { get; set; }
}

public sealed class DocumentJob : Record
{
    public Guid DocumentId { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset? ClaimedUntil { get; set; }
    public Guid? ClaimId { get; set; }
}

/// <summary>Claim-based job queue for <see cref="DocumentIntelligenceStatus"/> analysis, shaped identically to
/// <see cref="DocumentJob"/> so it can be processed by a worker using the exact same FOR UPDATE SKIP LOCKED pattern.</summary>
public sealed class DocumentIntelligenceJob : Record
{
    public Guid DocumentId { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset? ClaimedUntil { get; set; }
    public Guid? ClaimId { get; set; }
}

/// <summary>Claim-based job for embedding backfill. One row per document, reused across many claim cycles (unlike
/// the single-shot intelligence job) since a document can have far more chunks than fit in one claimed batch.</summary>
public sealed class DocumentEmbeddingJob : Record
{
    public Guid DocumentId { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset? ClaimedUntil { get; set; }
    public Guid? ClaimId { get; set; }
}

public sealed class TutorConversation : OwnedRecord
{
    public string Title { get; set; } = "";
}

public sealed class TutorMessage : Record
{
    public Guid ConversationId { get; set; }
    public string Role { get; set; } = "";
    public string Text { get; set; } = "";
    public Guid? ConceptId { get; set; }
    public Guid? DocumentId { get; set; }
    public bool? Helpful { get; set; }
}

public sealed class AiRequest : OwnedRecord
{
    public int? ElapsedMs { get; set; }
    public string Provider { get; set; } = "";
    public string Model { get; set; } = "";
    public string Status { get; set; } = "";
    public int? InputTokens { get; set; }
    public int? OutputTokens { get; set; }
}

public sealed class Classroom : OwnedRecord
{
    public string Name { get; set; } = "";
}

public sealed class Membership : Record
{
    public bool RequestedByStudent { get; set; }
    public Guid ClassroomId { get; set; }
    public Guid StudentId { get; set; }
    public DateTimeOffset? AcceptedAt { get; set; }
}

public sealed class Assignment : Record
{
    public Guid ClassroomId { get; set; }
    public Guid? AssessmentId { get; set; }
    public bool IsGraded { get; set; }
    public string Title { get; set; } = "";
    public DateTimeOffset DueAt { get; set; }
}

public sealed class Submission : Record
{
    public Guid AssignmentId { get; set; }
    public Guid StudentId { get; set; }
    public Guid? AttemptId { get; set; }
}
