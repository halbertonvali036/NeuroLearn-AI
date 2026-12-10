namespace NeuroLearn.Domain;

public enum DocumentStatus { Uploaded, Pending, Processing, Completed, Failed }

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
