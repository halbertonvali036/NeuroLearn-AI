namespace NeuroLearn.Domain;

public enum AnnouncementAudience { All, Students, Teachers, Administrators }
public enum AnnouncementStatus { Draft, Published, Archived }
public enum FeedbackCategory { General, Bug, Content, Ai, Account }
public enum FeedbackStatus { Open, Reviewed, Resolved, Dismissed }

/// <summary>Presentation and entitlement tier. No payment processor is integrated; Pro is granted by administrators.</summary>
public enum PlanTier { Free = 0, Pro = 1 }

public enum TeacherApplicationStatus { Pending = 0, Approved = 1, Rejected = 2, Withdrawn = 3 }

/// <summary>
/// A request from a learner to become a classroom teacher. Deliberately separate from the Teacher role:
/// the role is granted only when a SuperAdmin approves the application, and rejected applications never
/// carry any elevated permission. Owned by the applicant for data-access scoping.
/// </summary>
public sealed class TeacherApplication : OwnedRecord
{
    public string FullName { get; set; } = "";
    public string Email { get; set; } = "";
    public string Institution { get; set; } = "";
    public string SubjectArea { get; set; } = "";
    public string Motivation { get; set; } = "";
    public TeacherApplicationStatus Status { get; set; } = TeacherApplicationStatus.Pending;
    public string? ReviewNote { get; set; }
    public Guid? ReviewedBy { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Platform-wide notice authored by administrators. Kept outside <see cref="OwnedRecord"/> because its lifecycle is
/// organisation-scoped, not student-scoped; publishing fans out ordinary <see cref="Notification"/> rows so the
/// existing student notification endpoint stays the single delivery path.
/// </summary>
public sealed class Announcement : Record
{
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public AnnouncementAudience Audience { get; set; }
    public AnnouncementStatus Status { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Student- or admin-submitted feedback. Deliberately has no FK to <see cref="User"/>: feedback must survive the
/// author's account deletion so administrators can still act on a report, and an admin deleting an account must
/// never silently erase that account's moderation history.
/// </summary>
public sealed class Feedback : Record
{
    public Guid OwnerId { get; set; }
    public string OwnerEmail { get; set; } = "";
    public FeedbackCategory Category { get; set; }
    public string Subject { get; set; } = "";
    public string Message { get; set; } = "";
    public int? Rating { get; set; }
    public FeedbackStatus Status { get; set; }
    public string? AdminNote { get; set; }
    public Guid? HandledBy { get; set; }
    public DateTimeOffset? HandledAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// A small, typed key/value store for administrator-editable platform configuration. Only keys declared in
/// <c>PlatformSettings.Known</c> are accepted, so this never becomes an arbitrary unvalidated configuration channel.
/// </summary>
public sealed class PlatformSetting
{
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? UpdatedBy { get; set; }
}

/// <summary>
/// Immutable administrative audit trail. Intentionally independent of the per-owner <see cref="AuditEvent"/> stream
/// and of any FK to users: revocation or deletion of an actor must never remove the record of what that actor did.
/// </summary>
public sealed class AdminAuditLog
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? ActorId { get; set; }
    public string ActorEmail { get; set; } = "";
    public string Action { get; set; } = "";
    public string TargetType { get; set; } = "";
    public string? TargetId { get; set; }
    public string? Details { get; set; }
    public string? IpAddress { get; set; }
    public string? UserAgent { get; set; }
}
