namespace NeuroLearn.Domain;

public enum TaskKind { Study, Break, Deadline }
public enum Priority { Low, Medium, High }

public sealed class StudyTask : OwnedRecord
{
    public Guid? ConceptId { get; set; }
    public string Title { get; set; } = "";
    public DateOnly Date { get; set; }
    public int? StartMinute { get; set; }
    public int Minutes { get; set; }
    public TaskKind Kind { get; set; }
    public Priority Priority { get; set; }
    public bool Locked { get; set; }
    public bool Generated { get; set; }
    public string? Reason { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
}

public sealed class LearningActivity : OwnedRecord
{
    public Guid SourceId { get; set; }
    public Guid? SubjectId { get; set; }
    public string Kind { get; set; } = "";
    public string Title { get; set; } = "";
    public int Minutes { get; set; }
}

public sealed class LearningGoal : OwnedRecord
{
    public string Title { get; set; } = "";
    public int? DailyMinutes { get; set; }
    public bool Completed { get; set; }
}

public sealed class StudyAvailability : OwnedRecord
{
    public DayOfWeek Day { get; set; }
    public int FromMinute { get; set; }
    public int UntilMinute { get; set; }
}

public sealed class Deck : OwnedRecord
{
    public string Name { get; set; } = "";
}

public sealed class Card : Record
{
    public Guid DeckId { get; set; }
    public string Front { get; set; } = "";
    public string Back { get; set; } = "";
    public DateTimeOffset NextReview { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastReview { get; set; }
    public double Ease { get; set; } = 2.5;
    public int IntervalDays { get; set; }
    public int Repetitions { get; set; }
    public Guid? ConceptId { get; set; }
    public string? SourceReference { get; set; }
}

public enum ReviewRating { Again, Hard, Good, Easy }
public sealed class CardReview : OwnedRecord
{
    public Guid CardId { get; set; }
    public Guid SubmissionId { get; set; }
    public ReviewRating Rating { get; set; }
    public int IntervalDays { get; set; }
    public double Ease { get; set; }
    public int Repetitions { get; set; }
    public DateTimeOffset NextReview { get; set; }
}

public enum FocusStatus { Running, Paused, Completed, Cancelled }

public sealed class FocusSession : OwnedRecord
{
    public int PlannedMinutes { get; set; }
    public int ActiveSeconds { get; set; }
    public FocusStatus Status { get; set; }
    public DateTimeOffset? RunningSince { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public string? Energy { get; set; }
}

public sealed class Notification : OwnedRecord
{
    public Guid? ClassroomId { get; set; }
    public string DeduplicationKey { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Title { get; set; } = "";
    public DateTimeOffset? ReadAt { get; set; }
}

public sealed class AuditEvent : OwnedRecord
{
    public string Action { get; set; } = "";
}
