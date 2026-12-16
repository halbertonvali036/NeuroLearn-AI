using Microsoft.EntityFrameworkCore;
using NeuroLearn.Application;
using NeuroLearn.Domain;

namespace NeuroLearn.Infrastructure;

public sealed class WorkspaceService(LearningDb db, CurriculumService curriculum, AssessmentService assessments, PlannerService planner,
    Documents documents, Productivity productivity, TimeProvider clock)
{
    public async Task<ProfileDto> Profile(Guid owner, CancellationToken ct)
    {
        var row = await (from p in db.Profiles.AsNoTracking()
                         join u in db.Users.AsNoTracking() on p.UserId equals u.Id
                         where p.UserId == owner
                         select new { Profile = p, Email = u.Email ?? "", u.CreatedAt }).SingleAsync(ct);
        return ToProfile(row.Profile, row.Email, row.CreatedAt);
    }

    private static ProfileDto ToProfile(UserProfile profile, string email, DateTimeOffset createdAt) =>
        new(profile.Name, profile.Goal, email, createdAt, profile.AvatarKey.HasValue, profile.AvatarKey?.ToString("N"),
            profile.Plan == PlanTier.Pro ? "pro" : "free", profile.Biography, profile.EducationLevel);

    public async Task<ProfileDto> SaveProfile(Guid owner, ProfileDto profile, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(owner, ct);
        var entry = await db.Profiles.SingleAsync(p => p.UserId == owner, ct);
        entry.Name = CurriculumService.Required(profile.Name, 40);
        entry.Goal = profile.Goal?.Trim() ?? "";
        // Older clients omit these fields. An explicit empty string clears them.
        if (profile.Biography is { } biography) entry.Biography = biography.Trim();
        if (profile.EducationLevel is { } level) entry.EducationLevel = level.Trim();
        if (entry.Name.Length < 2 || entry.Goal.Length > 120 || entry.Biography.Length > 500 || entry.EducationLevel.Length > 80 ||
            entry.Name.Contains('\0') || entry.Goal.Contains('\0') || entry.Biography.Contains('\0') || entry.EducationLevel.Contains('\0'))
            throw RequestProblem.Invalid("Check the profile field lengths and remove invalid characters.");
        var user = await db.Users.SingleAsync(u => u.Id == owner, ct);
        user.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ToProfile(entry, user.Email ?? "", user.CreatedAt);
    }

    public Task<List<ProfileSessionDto>> ActiveSessions(Guid owner, Guid current, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        // Include rotated tokens for the original sign-in time, but only list live families.
        return db.RefreshTokens.Where(token => token.OwnerId == owner)
            .GroupBy(token => token.Family)
            .Where(group => group.Any(token => token.RevokedAt == null && token.ExpiresAt > now))
            .OrderByDescending(group => group.Key == current).ThenByDescending(group => group.Max(token => token.CreatedAt))
            .Select(group => new ProfileSessionDto(group.Key, group.Key == current, group.Min(token => token.CreatedAt),
                group.Max(token => token.CreatedAt), group.Max(token => token.ExpiresAt)))
            .ToListAsync(ct);
    }

    public async Task<PreferencesDto> Preferences(Guid owner, CancellationToken ct) =>
        PreferenceDto(await db.Preferences.AsNoTracking().SingleAsync(p => p.UserId == owner, ct));

    public async Task<PreferencesDto> SavePreferences(Guid owner, PreferencesDto input, CancellationToken ct)
    {
        if (input.Language is not ("en" or "es" or "tr") || input.Theme is not ("light" or "dark" or "system") || input.Font is < 90 or > 130)
            throw RequestProblem.Invalid("Unsupported language, theme or font size.");
        PlannerService.FindTimeZone(input.TimeZone);
        await using var transaction = await db.LockOwner(owner, ct);
        var row = await db.Preferences.SingleAsync(p => p.UserId == owner, ct);
        row.Theme = input.Theme; row.Language = input.Language; row.TimeZone = input.TimeZone; row.Font = input.Font;
        row.Contrast = input.Contrast; row.Motion = input.Motion; row.Spacing = input.Spacing; row.Notifications = input.Notifications;
        row.StudyReminders = input.StudyReminders; row.ExamReminders = input.ExamReminders;
        row.PlanNotifications = input.PlanNotifications; row.Announcements = input.Announcements;
        row.PreferredStudyMinutes = input.PreferredStudyMinutes;
        row.SidebarCompact = input.SidebarCompact;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return PreferenceDto(row);
    }

    public async Task<object> Workspace(Guid owner, CancellationToken ct)
    {
        var today = PlannerService.LocalDay(clock.GetUtcNow(), await planner.UserTimeZone(owner, ct));
        return new
        {
            Profile = await Profile(owner, ct),
            Preferences = await Preferences(owner, ct),
            Subjects = (await curriculum.List(owner, 0, 40, false, null, ct)).Items,
            Concepts = await curriculum.Catalog(owner, null, ct),
            Assessments = await assessments.History(owner, 0, 100, ct),
            Tasks = await planner.List(owner, today.AddDays(-30), today.AddDays(90), ct),
            Study = await Study(owner, 300, ct),
            Documents = (await documents.List(owner, null, 0, 40, ct)).Items,
            Decks = await productivity.Decks(owner, ct),
        };
    }

    public async Task<object> Dashboard(Guid owner, CancellationToken ct)
    {
        var zone = await planner.UserTimeZone(owner, ct);
        var today = PlannerService.LocalDay(clock.GetUtcNow(), zone);
        var cutoff = LocalStart(today.AddDays(-6), zone);
        var catalog = await curriculum.Catalog(owner, null, ct);
        var measured = catalog.Where(c => c.Mastery.HasValue).ToArray();
        var taskQuery = db.Tasks.AsNoTracking().Where(t => t.OwnerId == owner);
        var daily = (await taskQuery.Where(t => t.Date == today && t.Kind == TaskKind.Study).OrderBy(t => t.StartMinute).Take(25).ToListAsync(ct))
            .Select(PlannerService.ToDto).ToArray();
        var deadlines = (await taskQuery.Where(t => t.Date >= today && t.Kind == TaskKind.Deadline && t.CompletedAt == null)
            .OrderBy(t => t.Date).Take(20).ToListAsync(ct)).Select(PlannerService.ToDto).ToArray();
        return new
        {
            Today = today,
            SubjectCount = await curriculum.OwnedSubjects(owner).CountAsync(s => s.ArchivedAt == null, ct),
            Concepts = catalog.Length,
            AssessedConcepts = measured.Length,
            Mastery = measured.Length == 0 ? (double?)null : Math.Round(measured.Average(c => c.Mastery!.Value), 2),
            MasteredConcepts = measured.Count(c => c.Mastery >= 85),
            WeakConcepts = measured.Where(c => c.Mastery < 50).OrderBy(c => c.Mastery).Take(20).ToArray(),
            DailyTasks = daily,
            UpcomingAssessments = deadlines,
            WeeklyStudyMinutes = await db.Activity.Where(a => a.OwnerId == owner && a.CreatedAt >= cutoff).SumAsync(a => a.Minutes, ct),
            RecentActivity = await db.Activity.AsNoTracking().Where(a => a.OwnerId == owner).OrderByDescending(a => a.CreatedAt).Take(15)
                .Select(a => new { a.Id, a.Title, a.Minutes, At = a.CreatedAt, a.Kind, a.SubjectId }).ToArrayAsync(ct),
            Recommendations = CurriculumService.Recommendations(catalog).Take(12),
            Goals = await db.Goals.AsNoTracking().Where(g => g.OwnerId == owner).OrderByDescending(g => g.CreatedAt).Take(30)
                .Select(g => new { g.Id, g.Title, g.DailyMinutes, g.Completed }).ToArrayAsync(ct)
        };
    }

    public async Task<object> Analytics(Guid owner, int days, CancellationToken ct)
    {
        var zone = await planner.UserTimeZone(owner, ct);
        var today = PlannerService.LocalDay(clock.GetUtcNow(), zone);
        var from = today.AddDays(1 - days);
        var cutoff = LocalStart(from, zone);
        var activities = db.Activity.AsNoTracking().Where(a => a.OwnerId == owner && a.CreatedAt >= cutoff);
        // Compute per-calendar-day UTC boundaries in the learner's zone, including DST transitions.
        var boundaries = Enumerable.Range(0, days + 1).Select(i => LocalStart(from.AddDays(i), zone)).ToArray();
        var totals = await activities.Where(a => a.Minutes > 0)
            .GroupBy(a => a.CreatedAt).Select(g => new { At = g.Key, Minutes = g.Sum(x => x.Minutes) }).ToListAsync(ct);
        var catalog = await curriculum.Catalog(owner, null, ct);
        return new
        {
            Period = new { From = from, Until = today },
            StudyByDay = Enumerable.Range(0, days).Select(i => new { Date = from.AddDays(i),
                Minutes = totals.Where(t => t.At >= boundaries[i] && t.At < boundaries[i + 1]).Sum(t => t.Minutes) }),
            MasteryTrend = await db.MasteryHistory.AsNoTracking().Where(m => m.OwnerId == owner && m.CreatedAt >= cutoff)
                .GroupBy(m => new { m.AttemptId, m.CreatedAt }).OrderBy(g => g.Key.CreatedAt).Take(300)
                .Select(g => new { At = g.Key.CreatedAt, Mastery = g.Average(m => m.Score), MeasuredConcepts = g.Count() }).ToArrayAsync(ct),
            Assessments = await assessments.History(owner, 0, 50, ct),
            SubjectPerformance = catalog.GroupBy(c => c.SubjectId).Select(g => new { SubjectId = g.Key, Concepts = g.Count(), Mastery = g.Average(c => c.Mastery) }),
            Concepts = catalog,
            FlashcardReviews = await db.Reviews.Where(r => r.OwnerId == owner && r.CreatedAt >= cutoff).CountAsync(ct),
            FocusMinutes = await activities.Where(a => a.Kind == "focus").SumAsync(a => a.Minutes, ct),
            StudyTasks = await db.Tasks.CountAsync(t => t.OwnerId == owner && t.Kind == TaskKind.Study && t.Date >= from && t.Date <= today, ct),
            CompletedTasks = await db.Tasks.CountAsync(t => t.OwnerId == owner && t.Kind == TaskKind.Study && t.Date >= from && t.Date <= today && t.CompletedAt != null, ct)
        };
    }

    private Task<StudyEntryDto[]> Study(Guid owner, int limit, CancellationToken ct) => db.Activity.AsNoTracking()
        .Where(a => a.OwnerId == owner && a.Minutes > 0).OrderByDescending(a => a.CreatedAt).Take(limit)
        .Select(a => new StudyEntryDto(a.Id, a.Title, a.Minutes, a.CreatedAt, a.SubjectId, a.Kind, null)).ToArrayAsync(ct);

    private static PreferencesDto PreferenceDto(UserPreferences p) =>
        new(p.Theme, p.Language == "az" ? "en" : p.Language, p.Font, p.Contrast, p.Motion, p.Spacing, p.Notifications, p.TimeZone,
            p.StudyReminders, p.ExamReminders, p.PlanNotifications, p.Announcements, p.PreferredStudyMinutes, p.SidebarCompact);

    public static DateTimeOffset LocalStart(DateOnly day, TimeZoneInfo zone)
    {
        var local = day.ToDateTime(TimeOnly.MinValue);
        while (zone.IsInvalidTime(local)) local = local.AddMinutes(1);
        return new(TimeZoneInfo.ConvertTimeToUtc(local, zone));
    }
}
