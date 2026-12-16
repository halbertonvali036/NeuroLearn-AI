using Microsoft.AspNetCore.Identity;
using NeuroLearn.Domain;

namespace NeuroLearn.Infrastructure;

public sealed class User : IdentityUser<Guid>
{
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? DisabledAt { get; set; }
}

public sealed class UserProfile
{
    public Guid UserId { get; set; }
    public string Name { get; set; } = "";
    public string Goal { get; set; } = "";
    [System.ComponentModel.DataAnnotations.MaxLength(500)]
    public string Biography { get; set; } = "";
    [System.ComponentModel.DataAnnotations.MaxLength(80)]
    public string EducationLevel { get; set; } = "";
    /// <summary>Key of the current avatar blob in <see cref="FileBlob"/>. Null when no picture is uploaded.</summary>
    public Guid? AvatarKey { get; set; }
    public PlanTier Plan { get; set; } = PlanTier.Free;
}

public sealed class UserPreferences
{
    public Guid UserId { get; set; }
    public string Language { get; set; } = "en";
    public string TimeZone { get; set; } = "UTC";
    public string Theme { get; set; } = "light";
    public int Font { get; set; } = 100;
    public bool Contrast { get; set; }
    public bool Motion { get; set; }
    public bool Spacing { get; set; }
    public bool Notifications { get; set; } = true;
    public bool StudyReminders { get; set; } = true;
    public bool ExamReminders { get; set; } = true;
    public bool PlanNotifications { get; set; } = true;
    public bool Announcements { get; set; } = true;
    public int PreferredStudyMinutes { get; set; } = 25;
    public bool SidebarCompact { get; set; }
}

public sealed class RefreshToken : OwnedRecord
{
    public Guid Family { get; set; }
    public string Hash { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public DateTimeOffset? RotatedAt { get; set; }
}

/// <summary>Authentication policy switches bound from the <c>Auth</c> configuration section.</summary>
public sealed class AuthOptions
{
    /// <summary>New password accounts must confirm their email before they can sign in. Defaults to true in
    /// Production and false in Development/Testing so local and browser test runs do not need a mail server;
    /// existing accounts are grandfathered by the accompanying migration.</summary>
    public bool RequireEmailVerification { get; set; } = true;
}

public enum EmailCodePurpose
{
    VerifyEmail = 0,
    ResetPassword = 1
}

/// <summary>
/// One hashed verification code per owner, plus a separate send-pacing row for password reset. The plaintext code is never stored:
/// only a keyed hash plus the per-code salt, so a database read cannot reveal a usable code. Resend pacing and
/// brute-force attempt counters live on the same row so both are enforced atomically under the owner lock.
/// </summary>
public sealed class EmailCode : OwnedRecord
{
    public EmailCodePurpose Purpose { get; set; }
    public string Hash { get; set; } = "";
    public string Salt { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset? ConsumedAt { get; set; }
    public DateTimeOffset? LastSentAt { get; set; }
    public int SendCount { get; set; }
    public DateTimeOffset? SendWindowStartedAt { get; set; }
}
