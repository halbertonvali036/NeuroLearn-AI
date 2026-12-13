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
