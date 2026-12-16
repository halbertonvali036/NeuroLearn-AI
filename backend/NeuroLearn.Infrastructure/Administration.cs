using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NeuroLearn.Application;
using NeuroLearn.Domain;

namespace NeuroLearn.Infrastructure;

public static class AdminRoleNames
{
    public const string Student = "Student";
    public const string Teacher = "Teacher";
    public const string Administrator = "Administrator";
    public const string SuperAdmin = "SuperAdmin";
    public static readonly string[] All = [Student, Teacher, Administrator, SuperAdmin];
    public static readonly string[] AdminLevel = [Administrator, SuperAdmin];
    public static bool IsAdminLevel(string role) => role is Administrator or SuperAdmin;
}

/// <summary>Identity of the caller, resolved from the authenticated JWT plus request metadata for the audit trail.</summary>
public sealed record AdminRequestContext(Guid Id, IReadOnlyList<string> Roles, string? IpAddress, string? UserAgent)
{
    public bool IsSuperAdmin => Roles.Contains(AdminRoleNames.SuperAdmin);
}

public sealed record AdminOverviewDto(
    int TotalUsers, int ActiveUsers30d, int NewUsers7d, int Students, int Teachers, int Administrators, int SuperAdmins,
    int SuspendedUsers, int ActiveSessions, int TotalSubjects, int TotalConcepts, int TotalDocuments,
    int ProcessingDocuments, int FailedDocuments, int AssessmentsTaken, double? AverageMastery,
    int OpenFeedback, int PublishedAnnouncements, int AiRequests24h, int AiFailures24h, int AiRequests7d,
    long AiTokens7d, DateTimeOffset GeneratedAt);

public sealed record AdminUserDto(Guid Id, string Email, string DisplayName, IReadOnlyList<string> Roles,
    bool Suspended, DateTimeOffset CreatedAt, DateTimeOffset? LastLoginAt, int Documents, int AiRequests30d,
    bool HasAvatar = false, string? AvatarVersion = null, string Plan = "free");

public sealed record AdminUserFacets(int Total, int Students, int Teachers, int Administrators, int SuperAdmins, int Suspended);

public sealed record AdminUserPage(IReadOnlyList<AdminUserDto> Items, int Offset, int Limit, int Total, AdminUserFacets Facets);

public sealed record AdminUserEventDto(string Action, DateTimeOffset At);

public sealed record AdminUserDetailDto(AdminUserDto User, int Subjects, int Concepts, int Conversations, int Decks,
    int FeedbackSubmitted, IReadOnlyList<AdminUserEventDto> RecentActivity);

public sealed record AdminRoleDto(string Name, string Description, int UserCount, IReadOnlyList<string> Permissions);

public sealed record AdminPermissionDto(string Key, string Label, string Description, IReadOnlyList<string> Roles);

public sealed record AdminRolesDto(IReadOnlyList<AdminRoleDto> Roles, IReadOnlyList<AdminPermissionDto> Permissions);

public sealed record AdminTeacherDto(Guid Id, string Email, string DisplayName, bool Suspended, DateTimeOffset CreatedAt,
    int Classrooms, int Students, int Assignments, bool HasAvatar = false, string? AvatarVersion = null, string Plan = "free");

public sealed record AdminAiProviderDto(string Name, bool Configured, bool Streaming, bool Embeddings);

public sealed record AdminAiModelUsageDto(string Provider, string Model, int Requests, int Failed, long InputTokens, long OutputTokens);

public sealed record AdminAiDayUsageDto(string Date, int Requests, int Failed, long Tokens);

public sealed record AdminAiUsageDto(int Days, IReadOnlyList<AdminAiProviderDto> Providers, int TotalRequests, int Succeeded,
    int Failed, long InputTokens, long OutputTokens, IReadOnlyList<AdminAiModelUsageDto> ByModel,
    IReadOnlyList<AdminAiDayUsageDto> ByDay, IReadOnlyList<AdminAiModelUsageDto> ByStatus, int ActiveConfigDailyLimit);

public sealed record AdminDocumentFailureDto(Guid Id, string Name, string? ErrorCode, DateTimeOffset UpdatedAt, string OwnerEmail);

public sealed record AdminDocumentsDto(int Total, int Processing, int Completed, int Failed, int Pending, int Uploaded,
    int IntelligencePending, int IntelligenceFailed, int Sections, int Chunks, int EmbeddedChunks, int Subjects,
    int Concepts, int Decks, int Cards, int AssessmentsTaken, IReadOnlyList<AdminDocumentFailureDto> RecentFailures);

public sealed record AdminHealthCheckDto(string Name, string Status, string Detail);

public sealed record AdminHealthDto(string Status, string Environment, string Version, long UptimeSeconds,
    double DatabaseLatencyMs, int PendingMigrations, int AppliedMigrations, long ManagedMemoryMb,
    int DocumentBacklog, int IntelligenceBacklog, int EmbeddingBacklog, DateTimeOffset GeneratedAt,
    IReadOnlyList<AdminHealthCheckDto> Checks);

public sealed record AdminAuditDto(Guid Id, DateTimeOffset At, Guid? ActorId, string ActorEmail, string Action,
    string TargetType, string? TargetId, string? Details, string? IpAddress, string? UserAgent);

public sealed record AdminAnnouncementDto(Guid Id, string Title, string Body, AnnouncementAudience Audience,
    AnnouncementStatus Status, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, DateTimeOffset? PublishedAt,
    string CreatedByEmail);

public sealed record AdminFeedbackDto(Guid Id, Guid OwnerId, string OwnerEmail, FeedbackCategory Category,
    FeedbackStatus Status, string Subject, string Message, int? Rating, string? AdminNote, DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt, DateTimeOffset? HandledAt, string? HandledByEmail);

public sealed record AdminSettingDto(string Key, string Value, string Label, string Description, string Type,
    bool Editable, DateTimeOffset? UpdatedAt, string? UpdatedByEmail);

public sealed record PlatformSettingDefinition(string Key, string DefaultValue, string Label, string Description, string Type,
    Func<string, bool> Validate);

public static class PlatformSettingCatalog
{
    public const string PlatformName = "Platform.Name";
    public const string SupportEmail = "Platform.SupportEmail";
    public const string RegistrationEnabled = "Registration.Enabled";

    public static readonly IReadOnlyList<PlatformSettingDefinition> Known =
    [
        new(PlatformName, "NeuroLearn AI", "Platform name", "Shown in the administrative shell and documentation exports.", "text",
            value => value.Length is >= 2 and <= 60),
        new(SupportEmail, "", "Support email", "Displayed to administrators as the escalation contact. Leave empty to hide.", "email",
            value => value.Length == 0 || (value.Length <= 254 && value.Contains('@') && !value.Contains(' '))),
        new(RegistrationEnabled, "true", "Public registration", "When disabled, the public registration endpoint rejects new sign-ups.", "boolean",
            value => bool.TryParse(value, out _)),
        new(AiOrchestrator.FreePlanDailyLimitKey, AiOrchestrator.FreePlanDefaultDailyLimit.ToString(), "Free plan daily AI limit",
            "Maximum AI requests per learner per UTC day on the Free plan. 0 disables the plan-specific cap (the global AI cap still applies).", "number",
            value => int.TryParse(value, out var parsed) && parsed is >= 0 and <= 10_000),
        new(AiOrchestrator.ProPlanDailyLimitKey, AiOrchestrator.ProPlanDefaultDailyLimit.ToString(), "Pro plan daily AI limit",
            "Maximum AI requests per learner per UTC day on the Pro tier. 0 disables the plan-specific cap (the global AI cap still applies).", "number",
            value => int.TryParse(value, out var parsed) && parsed is >= 0 and <= 10_000)
    ];

    public static PlatformSettingDefinition? Find(string key) => Known.FirstOrDefault(item => item.Key == key);
}

/// <summary>
/// Reads the small, validated platform setting table. Registration enforcement lives here so the rule has exactly
/// one implementation rather than being re-derived in each entry point.
/// </summary>
public sealed class PlatformSettings(LearningDb db)
{
    public async Task<string> GetAsync(string key, CancellationToken ct)
    {
        var definition = PlatformSettingCatalog.Find(key) ?? throw new InvalidOperationException("Unknown platform setting.");
        var stored = await db.PlatformSettings.AsNoTracking().Where(s => s.Key == key).Select(s => s.Value).SingleOrDefaultAsync(ct);
        return stored ?? definition.DefaultValue;
    }

    public async Task<bool> RegistrationEnabledAsync(CancellationToken ct) =>
        bool.TryParse(await GetAsync(PlatformSettingCatalog.RegistrationEnabled, ct), out var enabled) && enabled;

    public async Task<string> PlatformNameAsync(CancellationToken ct) =>
        await GetAsync(PlatformSettingCatalog.PlatformName, ct);
}

public sealed class AdminService(LearningDb db, UserManager<User> users, TimeProvider clock, IPrivateFiles files,
    IEnumerable<IAiProvider> providers, IEmailSender emailSender,
    IHostEnvironment environment, IConfiguration configuration)
{
    // Fixed advisory-lock key (not per-owner) because the invariant it protects - "at least one SuperAdmin exists" -
    // spans every account that holds the role, not just the one being mutated in the current request.
    private const string SuperAdminGuardKey = "admin.superadmin-guard";

    private DateTimeOffset Now => clock.GetUtcNow();

    private static int ClampLimit(int limit) => Math.Clamp(limit, 1, 100);
    private static int ClampOffset(int offset) => Math.Clamp(offset, 0, 100_000);

    public async Task<AdminOverviewDto> OverviewAsync(CancellationToken ct)
    {
        var now = Now;
        var since24 = now.AddHours(-24);
        var since7 = now.AddDays(-7);
        var since30 = now.AddDays(-30);
        var roleCounts = await RoleCountsAsync(ct);
        var documents = await db.Documents.GroupBy(d => d.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Status, x => x.Count, ct);
        var ai24 = await db.AiRequests.CountAsync(r => r.CreatedAt >= since24, ct);
        var aiFail24 = await db.AiRequests.CountAsync(r => r.CreatedAt >= since24 && r.Status != "succeeded", ct);
        var ai7d = await db.AiRequests.CountAsync(r => r.CreatedAt >= since7, ct);
        var tokens7d = await db.AiRequests.Where(r => r.CreatedAt >= since7)
            .SumAsync(r => (long?)((r.InputTokens ?? 0) + (r.OutputTokens ?? 0)), ct) ?? 0;
        var mastery = await db.Mastery.AverageAsync(m => (double?)m.Score, ct);
        return new(
            TotalUsers: await db.Users.CountAsync(ct),
            ActiveUsers30d: await db.Audit.Where(a => a.CreatedAt >= since30 &&
                    (a.Action == "auth.login" || a.Action == "auth.registered" || a.Action == "auth.refresh"))
                .Select(a => a.OwnerId).Distinct().CountAsync(ct),
            NewUsers7d: await db.Users.CountAsync(u => u.CreatedAt >= since7, ct),
            Students: roleCounts.GetValueOrDefault(AdminRoleNames.Student),
            Teachers: roleCounts.GetValueOrDefault(AdminRoleNames.Teacher),
            Administrators: roleCounts.GetValueOrDefault(AdminRoleNames.Administrator),
            SuperAdmins: roleCounts.GetValueOrDefault(AdminRoleNames.SuperAdmin),
            SuspendedUsers: await db.Users.CountAsync(u => u.DisabledAt != null, ct),
            ActiveSessions: await db.RefreshTokens.CountAsync(t => t.RevokedAt == null && t.ExpiresAt > now, ct),
            TotalSubjects: await db.Subjects.CountAsync(ct),
            TotalConcepts: await db.Concepts.CountAsync(ct),
            TotalDocuments: documents.Values.Sum(),
            ProcessingDocuments: documents.GetValueOrDefault(DocumentStatus.Processing) + documents.GetValueOrDefault(DocumentStatus.Pending),
            FailedDocuments: documents.GetValueOrDefault(DocumentStatus.Failed),
            AssessmentsTaken: await db.Attempts.CountAsync(a => a.CompletedAt != null, ct),
            AverageMastery: mastery,
            OpenFeedback: await db.Feedback.CountAsync(f => f.Status == FeedbackStatus.Open, ct),
            PublishedAnnouncements: await db.Announcements.CountAsync(a => a.Status == AnnouncementStatus.Published, ct),
            AiRequests24h: ai24, AiFailures24h: aiFail24, AiRequests7d: ai7d, AiTokens7d: tokens7d,
            GeneratedAt: now);
    }

    public async Task<AdminUserPage> UsersAsync(string? search, string? role, string? status, int offset, int limit, CancellationToken ct)
    {
        offset = ClampOffset(offset);
        limit = ClampLimit(limit);
        var query = db.Users.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToUpperInvariant();
            query = query.Where(u => (u.NormalizedEmail != null && u.NormalizedEmail.Contains(term)) ||
                (u.NormalizedUserName != null && u.NormalizedUserName.Contains(term)) ||
                db.Profiles.Any(p => p.UserId == u.Id && p.Name.ToUpper().Contains(term)));
        }
        if (!string.IsNullOrWhiteSpace(role) && AdminRoleNames.All.Contains(role, StringComparer.Ordinal))
            query = query.Where(u => db.UserRoles.Any(ur => ur.UserId == u.Id &&
                db.Roles.Any(r => r.Id == ur.RoleId && r.Name == role)));
        if (status == "suspended") query = query.Where(u => u.DisabledAt != null);
        else if (status == "active") query = query.Where(u => u.DisabledAt == null);

        var total = await query.CountAsync(ct);
        var since30 = Now.AddDays(-30);
        var rows = await query.OrderByDescending(u => u.CreatedAt).ThenBy(u => u.Id).Skip(offset).Take(limit)
            .Select(u => new UserRow(u.Id, u.Email ?? "", u.UserName ?? "", u.DisabledAt, u.CreatedAt,
                db.Profiles.Where(p => p.UserId == u.Id).Select(p => p.Name).FirstOrDefault() ?? "",
                db.Audit.Where(a => a.OwnerId == u.Id && a.Action == "auth.login").Max(a => (DateTimeOffset?)a.CreatedAt),
                db.Documents.Count(d => d.OwnerId == u.Id),
                db.AiRequests.Count(r => r.OwnerId == u.Id && r.CreatedAt >= since30),
                db.Profiles.Where(p => p.UserId == u.Id).Select(p => p.AvatarKey).FirstOrDefault(),
                db.Profiles.Where(p => p.UserId == u.Id).Select(p => p.Plan).FirstOrDefault()))
            .ToListAsync(ct);
        var roles = await RolesForAsync(rows.Select(r => r.Id).ToArray(), ct);
        var counts = await RoleCountsAsync(ct);
        return new(rows.Select(r => new AdminUserDto(r.Id, r.Email, r.UserName, roles.GetValueOrDefault(r.Id) ?? [], r.DisabledAt != null,
                r.CreatedAt, r.LastLoginAt, r.Documents, r.AiRequests30d, r.AvatarKey.HasValue, r.AvatarKey?.ToString("N"),
                r.Plan == PlanTier.Pro ? "pro" : "free")).ToArray(), offset, limit, total,
            new(total, counts.GetValueOrDefault(AdminRoleNames.Student), counts.GetValueOrDefault(AdminRoleNames.Teacher),
                counts.GetValueOrDefault(AdminRoleNames.Administrator), counts.GetValueOrDefault(AdminRoleNames.SuperAdmin),
                await db.Users.CountAsync(u => u.DisabledAt != null, ct)));
    }

    public async Task<AdminUserDetailDto> UserAsync(Guid id, CancellationToken ct)
    {
        var since30 = Now.AddDays(-30);
        var row = await db.Users.AsNoTracking().Where(u => u.Id == id)
            .Select(u => new UserRow(u.Id, u.Email ?? "", u.UserName ?? "", u.DisabledAt, u.CreatedAt,
                db.Profiles.Where(p => p.UserId == u.Id).Select(p => p.Name).FirstOrDefault() ?? "",
                db.Audit.Where(a => a.OwnerId == u.Id && a.Action == "auth.login").Max(a => (DateTimeOffset?)a.CreatedAt),
                db.Documents.Count(d => d.OwnerId == u.Id),
                db.AiRequests.Count(r => r.OwnerId == u.Id && r.CreatedAt >= since30),
                db.Profiles.Where(p => p.UserId == u.Id).Select(p => p.AvatarKey).FirstOrDefault(),
                db.Profiles.Where(p => p.UserId == u.Id).Select(p => p.Plan).FirstOrDefault()))
            .SingleOrDefaultAsync(ct) ?? throw RequestProblem.Missing();
        var roles = await RolesForAsync([id], ct);
        var activity = await db.Audit.AsNoTracking().Where(a => a.OwnerId == id).OrderByDescending(a => a.CreatedAt)
            .Take(12).Select(a => new AdminUserEventDto(a.Action, a.CreatedAt)).ToListAsync(ct);
        return new(
            new(row.Id, row.Email, row.UserName, roles.GetValueOrDefault(id) ?? [], row.DisabledAt != null, row.CreatedAt,
                row.LastLoginAt, row.Documents, row.AiRequests30d, row.AvatarKey.HasValue, row.AvatarKey?.ToString("N"),
                row.Plan == PlanTier.Pro ? "pro" : "free"),
            await db.Subjects.CountAsync(s => s.OwnerId == id, ct),
            await db.Concepts.CountAsync(c => db.Topics.Any(t => t.Id == c.TopicId &&
                db.Subjects.Any(s => s.Id == t.SubjectId && s.OwnerId == id))),
            await db.Conversations.CountAsync(c => c.OwnerId == id, ct),
            await db.Decks.CountAsync(d => d.OwnerId == id, ct),
            await db.Feedback.CountAsync(f => f.OwnerId == id, ct),
            activity);
    }

    public async Task<AdminRolesDto> RolesAsync(CancellationToken ct)
    {
        var counts = await RoleCountsAsync(ct);
        var roles = new[]
        {
            new AdminRoleDto(AdminRoleNames.Student, "Default role for every public registration; scoped to personal learning data.",
                counts.GetValueOrDefault(AdminRoleNames.Student), PermissionsFor(AdminRoleNames.Student)),
            new AdminRoleDto(AdminRoleNames.Teacher, "Runs classrooms and assignments. Cannot reach administrative endpoints.",
                counts.GetValueOrDefault(AdminRoleNames.Teacher), PermissionsFor(AdminRoleNames.Teacher)),
            new AdminRoleDto(AdminRoleNames.Administrator, "Platform operations: users below admin level, content, announcements, feedback and monitoring.",
                counts.GetValueOrDefault(AdminRoleNames.Administrator), PermissionsFor(AdminRoleNames.Administrator)),
            new AdminRoleDto(AdminRoleNames.SuperAdmin, "Full platform control, including administrator accounts and platform settings.",
                counts.GetValueOrDefault(AdminRoleNames.SuperAdmin), PermissionsFor(AdminRoleNames.SuperAdmin))
        };
        return new(roles, PermissionCatalog);
    }

    public async Task<IReadOnlyList<AdminTeacherDto>> TeachersAsync(CancellationToken ct)
    {
        // The projection contains correlated counts, and EF Core cannot order a query by a member of a DTO
        // constructed in the projection itself, so ordering happens on the materialized page instead.
        var rows = await (from ur in db.UserRoles
                          join r in db.Roles on ur.RoleId equals r.Id
                          join u in db.Users on ur.UserId equals u.Id
                          where r.Name == AdminRoleNames.Teacher
                          select new
                          {
                              u.Id, Email = u.Email ?? "", Name = db.Profiles.Where(p => p.UserId == u.Id).Select(p => p.Name).FirstOrDefault() ?? "",
                              Suspended = u.DisabledAt != null, u.CreatedAt,
                              Classrooms = db.Classrooms.Count(c => c.OwnerId == u.Id),
                              Students = db.Memberships.Count(m => m.AcceptedAt != null && db.Classrooms.Any(c => c.Id == m.ClassroomId && c.OwnerId == u.Id)),
                              Assignments = db.Assignments.Count(a => db.Classrooms.Any(c => c.Id == a.ClassroomId && c.OwnerId == u.Id)),
                              AvatarKey = db.Profiles.Where(p => p.UserId == u.Id).Select(p => p.AvatarKey).FirstOrDefault(),
                              Plan = db.Profiles.Where(p => p.UserId == u.Id).Select(p => p.Plan).FirstOrDefault(),
                          })
            .ToListAsync(ct);
        return rows.Select(t => new AdminTeacherDto(t.Id, t.Email, t.Name, t.Suspended, t.CreatedAt, t.Classrooms, t.Students,
                t.Assignments, t.AvatarKey.HasValue, t.AvatarKey?.ToString("N"), t.Plan == PlanTier.Pro ? "pro" : "free"))
            .OrderBy(t => t.DisplayName).ThenBy(t => t.Email).ToArray();
    }

    public async Task<AdminAiUsageDto> AiUsageAsync(int days, CancellationToken ct)
    {
        days = Math.Clamp(days, 1, 90);
        var since = Now.AddDays(-days);
        var query = db.AiRequests.AsNoTracking().Where(r => r.CreatedAt >= since && !r.Status.StartsWith("pending:"));
        var total = await query.CountAsync(ct);
        var failed = await query.CountAsync(r => r.Status != "succeeded", ct);
        var input = await query.SumAsync(r => (long?)r.InputTokens, ct) ?? 0;
        var output = await query.SumAsync(r => (long?)r.OutputTokens, ct) ?? 0;
        var modelRows = await query.GroupBy(r => new { r.Provider, r.Model })
            .Select(g => new
            {
                g.Key.Provider, g.Key.Model, Requests = g.Count(),
                Failed = g.Count(x => x.Status != "succeeded"),
                InputTokens = g.Sum(x => (long)(x.InputTokens ?? 0)),
                OutputTokens = g.Sum(x => (long)(x.OutputTokens ?? 0))
            }).ToListAsync(ct);
        var byModel = modelRows.OrderByDescending(x => x.Requests).ThenBy(x => x.Provider).ThenBy(x => x.Model)
            .Select(x => new AdminAiModelUsageDto(x.Provider, x.Model, x.Requests, x.Failed, x.InputTokens, x.OutputTokens))
            .ToArray();
        var statusRows = await query.GroupBy(r => new { r.Provider, r.Model, r.Status })
            .Select(g => new
            {
                g.Key.Provider, g.Key.Model, g.Key.Status, Requests = g.Count(),
                InputTokens = g.Sum(x => (long)(x.InputTokens ?? 0)),
                OutputTokens = g.Sum(x => (long)(x.OutputTokens ?? 0))
            }).ToListAsync(ct);
        var byStatus = statusRows.OrderByDescending(x => x.Requests)
            .Select(x => new AdminAiModelUsageDto(x.Provider, $"{x.Model} · {x.Status}", x.Requests,
                x.Status == "succeeded" ? 0 : x.Requests, x.InputTokens, x.OutputTokens))
            .ToArray();
        var stamps = await query.Select(r => new { r.CreatedAt, r.InputTokens, r.OutputTokens, r.Status }).ToListAsync(ct);
        var byDay = stamps.GroupBy(r => DateOnly.FromDateTime(r.CreatedAt.UtcDateTime))
            .OrderBy(g => g.Key)
            .Select(g => new AdminAiDayUsageDto(g.Key.ToString("yyyy-MM-dd"), g.Count(), g.Count(x => x.Status != "succeeded"),
                g.Sum(x => (long)((x.InputTokens ?? 0) + (x.OutputTokens ?? 0)))))
            .ToArray();
        var providerRows = providers.Where(EnabledProvider).Select(p => (p, availability: p as IAiProviderAvailability))
            .Where(x => x.availability is not null)
            .Select(x => new AdminAiProviderDto(x.p.Name, x.availability!.IsConfigured, x.p.SupportsStreaming, x.p.SupportsEmbeddings))
            .OrderBy(x => x.Name == "groq" ? 0 : x.Name == "openrouter" ? 1 : 2).ToArray();
        return new(days, providerRows, total, total - failed, failed, input, output, byModel, byDay, byStatus,
            configuration.GetValue("AI:DailyRequestLimitPerUser", 200));
    }

    public async Task<AdminDocumentsDto> DocumentsAsync(CancellationToken ct)
    {
        var status = await db.Documents.GroupBy(d => d.Status).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var intelligence = await db.Documents.GroupBy(d => d.IntelligenceStatus).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var failures = await db.Documents.AsNoTracking().Where(d => d.Status == DocumentStatus.Failed)
            .OrderByDescending(d => d.UpdatedAt).Take(12)
            .Select(d => new AdminDocumentFailureDto(d.Id, d.Name, d.ErrorCode, d.UpdatedAt,
                db.Users.Where(u => u.Id == d.OwnerId).Select(u => u.Email!).FirstOrDefault() ?? ""))
            .ToListAsync(ct);
        return new(
            status.Values.Sum(), status.GetValueOrDefault(DocumentStatus.Processing), status.GetValueOrDefault(DocumentStatus.Completed),
            status.GetValueOrDefault(DocumentStatus.Failed), status.GetValueOrDefault(DocumentStatus.Pending),
            status.GetValueOrDefault(DocumentStatus.Uploaded),
            intelligence.GetValueOrDefault(DocumentIntelligenceStatus.Pending) + intelligence.GetValueOrDefault(DocumentIntelligenceStatus.Processing),
            intelligence.GetValueOrDefault(DocumentIntelligenceStatus.Failed),
            await db.Sections.CountAsync(ct), await db.Chunks.CountAsync(ct), await db.Chunks.CountAsync(c => c.Embedding != null, ct),
            await db.Subjects.CountAsync(ct), await db.Concepts.CountAsync(ct), await db.Decks.CountAsync(ct), await db.Cards.CountAsync(ct),
            await db.Attempts.CountAsync(a => a.CompletedAt != null, ct), failures);
    }

    public async Task<AdminHealthDto> HealthAsync(CancellationToken ct)
    {
        var checks = new List<AdminHealthCheckDto>();
        var watch = Stopwatch.StartNew();
        var canConnect = false;
        Exception? databaseError = null;
        try { canConnect = await db.Database.CanConnectAsync(ct); }
        catch (Exception error) { databaseError = error; }
        watch.Stop();
        checks.Add(new("Database", canConnect ? "ok" : "error",
            canConnect ? $"PostgreSQL responded in {watch.ElapsedMilliseconds} ms." : "PostgreSQL is unreachable."));

        var pending = 0;
        var applied = 0;
        if (canConnect)
        {
            try
            {
                pending = (await db.Database.GetPendingMigrationsAsync(ct)).Count();
                applied = (await db.Database.GetAppliedMigrationsAsync(ct)).Count();
            }
            catch (Exception error) { databaseError = error; }
        }
        checks.Add(new("Schema", pending == 0 && canConnect ? "ok" : canConnect ? "warning" : "error",
            !canConnect ? "Cannot inspect migrations while the database is unreachable."
                : pending == 0 ? $"{applied} migrations applied; schema is current."
                : $"{pending} migration(s) pending; /health/ready reports unavailable until applied."));

        var backlog = await BacklogsAsync(canConnect, ct);
        checks.Add(new("Document workers", backlog.Document + backlog.Intelligence + backlog.Embedding == 0 ? "ok" : "warning",
            $"{backlog.Document} extraction, {backlog.Intelligence} intelligence and {backlog.Embedding} embedding job(s) queued."));

        var providerRows = providers.Where(EnabledProvider).Select(p => (p, availability: p as IAiProviderAvailability))
            .Where(x => x.availability is not null).ToArray();
        var configured = providerRows.Where(x => x.availability!.IsConfigured).ToArray();
        checks.Add(new("AI providers", configured.Length > 0 ? "ok" : "warning",
            configured.Length > 0
                ? $"{configured.Length} of {providerRows.Length} provider(s) configured: {string.Join(", ", configured.Select(x => x.p.Name))}."
                : "No AI provider credential is configured; AI features return 503."));

        string storageStatus;
        try
        {
            var probe = Guid.NewGuid();
            await using (var data = new MemoryStream("ok"u8.ToArray())) await files.StoreAsync(probe, data, ct);
            await files.DeleteAsync(probe, ct);
            storageStatus = "ok";
        }
        catch (Exception) { storageStatus = "error"; }
        checks.Add(new("Private storage", storageStatus, storageStatus == "ok"
            ? "Document storage is writable." : "Document storage is not writable."));

        checks.Add(new("Transactional email", emailSender.IsConfigured ? "ok" : "warning",
            emailSender.IsConfigured ? "Verification and password-reset email delivery is configured." : "Email delivery is not configured; verification and reset requests return 503."));

        if (databaseError is not null)
            checks.Add(new("Diagnostics", "warning", $"A diagnostic probe failed ({databaseError.GetType().Name}); details are intentionally not exposed."));

        var status = !canConnect ? "unhealthy" : pending > 0 || storageStatus != "ok" ? "degraded" : "healthy";
        long uptime = 0;
        try { uptime = (long)Math.Max(0, (Now - new DateTimeOffset(Process.GetCurrentProcess().StartTime.ToUniversalTime())).TotalSeconds); }
        catch (Exception) { /* Process start time can be unavailable in restricted hosts. */ }
        return new(status, environment.EnvironmentName,
            Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown",
            uptime, watch.Elapsed.TotalMilliseconds, pending, applied, GC.GetTotalMemory(false) / 1024 / 1024,
            backlog.Document, backlog.Intelligence, backlog.Embedding, Now, checks);
    }

    public async Task<(IReadOnlyList<AdminAuditDto> Items, int Total)> AuditAsync(string? action, string? targetType,
        string? targetId, int offset, int limit, CancellationToken ct)
    {
        offset = ClampOffset(offset);
        limit = ClampLimit(limit);
        var query = db.AdminAudit.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(action)) query = query.Where(a => a.Action == action);
        if (!string.IsNullOrWhiteSpace(targetType)) query = query.Where(a => a.TargetType == targetType);
        if (!string.IsNullOrWhiteSpace(targetId)) query = query.Where(a => a.TargetId == targetId);
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id).Skip(offset).Take(limit)
            .Select(a => new AdminAuditDto(a.Id, a.CreatedAt, a.ActorId, a.ActorEmail, a.Action, a.TargetType, a.TargetId,
                a.Details, a.IpAddress, a.UserAgent)).ToListAsync(ct);
        return (items, total);
    }

    public async Task<(IReadOnlyList<AdminAnnouncementDto> Items, int Total, int Published, int Drafts)> AnnouncementsAsync(
        int offset, int limit, CancellationToken ct)
    {
        offset = ClampOffset(offset);
        limit = ClampLimit(limit);
        var total = await db.Announcements.CountAsync(ct);
        var items = await (from a in db.Announcements.AsNoTracking()
                           orderby a.CreatedAt descending
                           select new AdminAnnouncementDto(a.Id, a.Title, a.Body, a.Audience, a.Status, a.CreatedAt, a.UpdatedAt,
                               a.PublishedAt, db.Users.Where(u => u.Id == a.CreatedBy).Select(u => u.Email!).FirstOrDefault() ?? "unknown"))
            .Skip(offset).Take(limit).ToListAsync(ct);
        return (items, total, await db.Announcements.CountAsync(a => a.Status == AnnouncementStatus.Published, ct),
            await db.Announcements.CountAsync(a => a.Status == AnnouncementStatus.Draft, ct));
    }

    public async Task<IReadOnlyList<AdminAnnouncementDto>> AnnouncementsForUserAsync(Guid userId, CancellationToken ct)
    {
        var roles = await users.GetRolesAsync(await users.FindByIdAsync(userId.ToString()) ?? throw RequestProblem.Missing());
        var audiences = new List<AnnouncementAudience> { AnnouncementAudience.All };
        if (roles.Contains(AdminRoleNames.Student)) audiences.Add(AnnouncementAudience.Students);
        if (roles.Contains(AdminRoleNames.Teacher)) audiences.Add(AnnouncementAudience.Teachers);
        if (roles.Contains(AdminRoleNames.Administrator) || roles.Contains(AdminRoleNames.SuperAdmin)) audiences.Add(AnnouncementAudience.Administrators);
        return await db.Announcements.AsNoTracking()
            .Where(a => a.Status == AnnouncementStatus.Published && audiences.Contains(a.Audience))
            .OrderByDescending(a => a.PublishedAt).Select(a => new AdminAnnouncementDto(a.Id, a.Title, a.Body, a.Audience, a.Status,
                a.CreatedAt, a.UpdatedAt, a.PublishedAt,
                db.Users.Where(u => u.Id == a.CreatedBy).Select(u => u.Email!).FirstOrDefault() ?? "unknown"))
            .Take(50).ToListAsync(ct);
    }

    public async Task<AdminAnnouncementDto> CreateAnnouncementAsync(AdminRequestContext actor, string title, string body,
        AnnouncementAudience audience, CancellationToken ct)
    {
        var now = Now;
        var announcement = new Announcement
        {
            Title = title.Trim(), Body = body.Trim(), Audience = audience, Status = AnnouncementStatus.Draft,
            CreatedBy = actor.Id, UpdatedBy = actor.Id, UpdatedAt = now
        };
        db.Announcements.Add(announcement);
        await WriteAuditAsync(actor, "announcement.created", "announcement", announcement.Id.ToString(),
            new { announcement.Title, Audience = audience.ToString(), Status = "Draft" }, ct);
        await db.SaveChangesAsync(ct);
        return await AnnouncementAsync(announcement.Id, ct);
    }

    public async Task<AdminAnnouncementDto> UpdateAnnouncementAsync(AdminRequestContext actor, Guid id, string title, string body,
        AnnouncementAudience audience, CancellationToken ct)
    {
        var announcement = await db.Announcements.SingleOrDefaultAsync(a => a.Id == id, ct) ?? throw RequestProblem.Missing();
        if (announcement.Status != AnnouncementStatus.Draft)
            throw RequestProblem.Conflict("Only draft announcements can be edited. Archive and create a new draft to change a published notice.");
        announcement.Title = title.Trim();
        announcement.Body = body.Trim();
        announcement.Audience = audience;
        announcement.UpdatedBy = actor.Id;
        announcement.UpdatedAt = Now;
        await WriteAuditAsync(actor, "announcement.updated", "announcement", id.ToString(),
            new { announcement.Title, Audience = audience.ToString() }, ct);
        await db.SaveChangesAsync(ct);
        return await AnnouncementAsync(id, ct);
    }

    public async Task<AdminAnnouncementDto> PublishAnnouncementAsync(AdminRequestContext actor, Guid id, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var announcement = await db.Announcements.SingleOrDefaultAsync(a => a.Id == id, ct) ?? throw RequestProblem.Missing();
        if (announcement.Status == AnnouncementStatus.Archived)
            throw RequestProblem.Conflict("Archived announcements cannot be published again.");
        var now = Now;
        if (announcement.Status != AnnouncementStatus.Published)
        {
            announcement.Status = AnnouncementStatus.Published;
            announcement.PublishedAt = now;
            announcement.UpdatedAt = now;
            announcement.UpdatedBy = actor.Id;
            var recipients = await RecipientsAsync(announcement.Audience, ct);
            foreach (var owner in recipients)
                db.Notifications.Add(new Notification
                {
                    OwnerId = owner, DeduplicationKey = $"announcement:{announcement.Id:N}", Kind = "announcement",
                    Title = announcement.Title, CreatedAt = now
                });
            await WriteAuditAsync(actor, "announcement.published", "announcement", id.ToString(),
                new { announcement.Title, Recipients = recipients.Count }, ct);
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return await AnnouncementAsync(id, ct);
    }

    public async Task<AdminAnnouncementDto> ArchiveAnnouncementAsync(AdminRequestContext actor, Guid id, CancellationToken ct)
    {
        var announcement = await db.Announcements.SingleOrDefaultAsync(a => a.Id == id, ct) ?? throw RequestProblem.Missing();
        announcement.Status = AnnouncementStatus.Archived;
        announcement.UpdatedAt = Now;
        announcement.UpdatedBy = actor.Id;
        await WriteAuditAsync(actor, "announcement.archived", "announcement", id.ToString(), new { announcement.Title }, ct);
        await db.SaveChangesAsync(ct);
        return await AnnouncementAsync(id, ct);
    }

    public async Task DeleteAnnouncementAsync(AdminRequestContext actor, Guid id, CancellationToken ct)
    {
        var announcement = await db.Announcements.SingleOrDefaultAsync(a => a.Id == id, ct) ?? throw RequestProblem.Missing();
        db.Announcements.Remove(announcement);
        await WriteAuditAsync(actor, "announcement.deleted", "announcement", id.ToString(), new { announcement.Title }, ct);
        await db.SaveChangesAsync(ct);
    }

    public async Task<(IReadOnlyList<AdminFeedbackDto> Items, int Total, int Open, int Resolved)> FeedbackAsync(string? status,
        int offset, int limit, CancellationToken ct)
    {
        offset = ClampOffset(offset);
        limit = ClampLimit(limit);
        var query = db.Feedback.AsNoTracking();
        FeedbackStatus? filter = Enum.TryParse<FeedbackStatus>(status, true, out var parsed) ? parsed : null;
        if (filter.HasValue) query = query.Where(f => f.Status == filter.Value);
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(f => f.CreatedAt).ThenByDescending(f => f.Id).Skip(offset).Take(limit)
            .Select(f => new AdminFeedbackDto(f.Id, f.OwnerId, f.OwnerEmail, f.Category, f.Status, f.Subject, f.Message,
                f.Rating, f.AdminNote, f.CreatedAt, f.UpdatedAt, f.HandledAt,
                f.HandledBy == null ? null : db.Users.Where(u => u.Id == f.HandledBy).Select(u => u.Email!).FirstOrDefault()))
            .ToListAsync(ct);
        return (items, total, await db.Feedback.CountAsync(f => f.Status == FeedbackStatus.Open, ct),
            await db.Feedback.CountAsync(f => f.Status == FeedbackStatus.Resolved, ct));
    }

    public async Task<AdminFeedbackDto> SubmitFeedbackAsync(Guid owner, string ownerEmail, FeedbackCategory category,
        string subject, string message, int? rating, CancellationToken ct)
    {
        var item = new Feedback
        {
            OwnerId = owner, OwnerEmail = ownerEmail, Category = category, Subject = subject.Trim(), Message = message.Trim(),
            Rating = rating, Status = FeedbackStatus.Open, UpdatedAt = Now
        };
        db.Feedback.Add(item);
        await db.SaveChangesAsync(ct);
        return new(item.Id, item.OwnerId, item.OwnerEmail, item.Category, item.Status, item.Subject, item.Message, item.Rating,
            item.AdminNote, item.CreatedAt, item.UpdatedAt, item.HandledAt, null);
    }

    public async Task<AdminFeedbackDto> UpdateFeedbackAsync(AdminRequestContext actor, Guid id, FeedbackStatus status,
        string? adminNote, CancellationToken ct)
    {
        var item = await db.Feedback.SingleOrDefaultAsync(f => f.Id == id, ct) ?? throw RequestProblem.Missing();
        item.Status = status;
        item.AdminNote = string.IsNullOrWhiteSpace(adminNote) ? null : adminNote.Trim();
        item.HandledBy = status == FeedbackStatus.Open ? null : actor.Id;
        item.HandledAt = status == FeedbackStatus.Open ? null : Now;
        item.UpdatedAt = Now;
        await WriteAuditAsync(actor, "feedback.updated", "feedback", id.ToString(),
            new { Status = status.ToString(), Noted = item.AdminNote is not null }, ct);
        await db.SaveChangesAsync(ct);
        return await FeedbackItemAsync(id, ct);
    }

    public async Task<IReadOnlyList<AdminSettingDto>> SettingsAsync(CancellationToken ct)
    {
        var rows = await db.PlatformSettings.AsNoTracking().ToListAsync(ct);
        var updaterIds = rows.Where(row => row.UpdatedBy.HasValue).Select(row => row.UpdatedBy!.Value).Distinct().ToArray();
        var emails = updaterIds.Length == 0
            ? new Dictionary<Guid, string>()
            : await db.Users.AsNoTracking().Where(u => updaterIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Email ?? "", ct);
        var stored = rows.ToDictionary(row => row.Key, StringComparer.Ordinal);
        return PlatformSettingCatalog.Known.Select(definition =>
        {
            var row = stored.GetValueOrDefault(definition.Key);
            return new AdminSettingDto(definition.Key, row?.Value ?? definition.DefaultValue, definition.Label, definition.Description,
                definition.Type, true, row?.UpdatedAt,
                row?.UpdatedBy is { } id ? emails.GetValueOrDefault(id) : null);
        }).ToArray();
    }

    public async Task<IReadOnlyList<AdminSettingDto>> UpdateSettingsAsync(AdminRequestContext actor,
        IReadOnlyDictionary<string, string> values, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw new RequestProblem(403, "Only a SuperAdmin can change platform settings");
        foreach (var (key, value) in values)
        {
            var definition = PlatformSettingCatalog.Find(key) ?? throw RequestProblem.Invalid($"Unknown setting '{key}'.");
            var normalized = value.Trim();
            if (!definition.Validate(normalized)) throw RequestProblem.Invalid($"'{definition.Label}' has an invalid value.");
            var row = await db.PlatformSettings.SingleOrDefaultAsync(s => s.Key == key, ct);
            if (row is null)
            {
                row = new PlatformSetting { Key = key };
                db.PlatformSettings.Add(row);
            }
            row.Value = normalized;
            row.UpdatedAt = Now;
            row.UpdatedBy = actor.Id;
        }
        await WriteAuditAsync(actor, "settings.updated", "settings", null, new { Keys = values.Keys.ToArray() }, ct);
        await db.SaveChangesAsync(ct);
        return await SettingsAsync(ct);
    }

    public async Task<AdminUserDetailDto> SetRolesAsync(AdminRequestContext actor, Guid targetId, IReadOnlyList<string> requested,
        CancellationToken ct)
    {
        var desired = requested.Select(r => r.Trim()).Where(r => r.Length > 0).Distinct(StringComparer.Ordinal).ToArray();
        if (desired.Length == 0) throw RequestProblem.Invalid("An account must keep at least one role.");
        if (desired.Any(r => !AdminRoleNames.All.Contains(r, StringComparer.Ordinal)))
            throw RequestProblem.Invalid("One or more roles are not recognized.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // Serializes against every other path that can drop the last SuperAdmin (SetStatusAsync, DeleteUserAsync):
        // the "others > 0" check below reads committed state, so without a shared lock two concurrent requests
        // against two different SuperAdmin accounts could each see "one other" and both proceed, leaving zero.
        await db.LockTransaction(SuperAdminGuardKey, ct);
        await db.LockTransaction(targetId.ToString(), ct);
        var target = await users.FindByIdAsync(targetId.ToString()) ?? throw RequestProblem.Missing();
        var current = await users.GetRolesAsync(target);
        if (desired.Contains(AdminRoleNames.Teacher) && !current.Contains(AdminRoleNames.Teacher))
            throw new RequestProblem(403, "Teacher access requires an approved application.");
        if (current.Contains(AdminRoleNames.Teacher) && !desired.Contains(AdminRoleNames.Teacher) && !actor.IsSuperAdmin)
            throw new RequestProblem(403, "Only a SuperAdmin can revoke teacher access.");
        if (!actor.IsSuperAdmin && (current.Concat(desired).Any(AdminRoleNames.IsAdminLevel)))
            throw new RequestProblem(403, "Only a SuperAdmin can manage administrator accounts");
        if (current.Contains(AdminRoleNames.SuperAdmin) && !desired.Contains(AdminRoleNames.SuperAdmin))
            await EnsureNotLastSuperAdminAsync(targetId, ct);
        if (current.OrderBy(r => r).SequenceEqual(desired.OrderBy(r => r), StringComparer.Ordinal))
        {
            await transaction.CommitAsync(ct);
            return await UserAsync(targetId, ct);
        }
        var removals = current.Except(desired).ToArray();
        if (removals.Length > 0)
        {
            var removed = await users.RemoveFromRolesAsync(target, removals);
            if (!removed.Succeeded) throw RequestProblem.Conflict("The role change could not be applied.");
        }
        var additions = desired.Except(current).ToArray();
        if (additions.Length > 0 && !(await users.AddToRolesAsync(target, additions)).Succeeded)
            throw RequestProblem.Conflict("The role change could not be applied.");
        await users.UpdateSecurityStampAsync(target);
        await RevokeTokensAsync(targetId, ct);
        await WriteAuditAsync(actor, "user.rolesChanged", "user", targetId.ToString(),
            new { Before = current.OrderBy(r => r).ToArray(), After = desired.OrderBy(r => r).ToArray() }, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return await UserAsync(targetId, ct);
    }

    public async Task<AdminUserDetailDto> SetStatusAsync(AdminRequestContext actor, Guid targetId, bool suspended, CancellationToken ct)
    {
        if (targetId == actor.Id) throw RequestProblem.Invalid("You cannot change the status of your own account.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (suspended) await db.LockTransaction(SuperAdminGuardKey, ct);
        var target = await users.FindByIdAsync(targetId.ToString()) ?? throw RequestProblem.Missing();
        var targetRoles = await users.GetRolesAsync(target);
        if (targetRoles.Any(AdminRoleNames.IsAdminLevel) && !actor.IsSuperAdmin)
            throw new RequestProblem(403, "Only a SuperAdmin can change an administrator account");
        if (suspended && targetRoles.Contains(AdminRoleNames.SuperAdmin)) await EnsureNotLastSuperAdminAsync(targetId, ct);
        if (suspended == target.DisabledAt.HasValue)
        {
            await transaction.CommitAsync(ct);
            return await UserAsync(targetId, ct);
        }
        target.DisabledAt = suspended ? Now : null;
        target.UpdatedAt = Now;
        var result = await users.UpdateAsync(target);
        if (!result.Succeeded) throw RequestProblem.Conflict("The account status could not be changed.");
        if (suspended)
        {
            await users.UpdateSecurityStampAsync(target);
            await RevokeTokensAsync(targetId, ct);
        }
        await WriteAuditAsync(actor, suspended ? "user.suspended" : "user.activated", "user", targetId.ToString(),
            new { target.Email }, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return await UserAsync(targetId, ct);
    }

    public async Task RevokeSessionsAsync(AdminRequestContext actor, Guid targetId, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var target = await users.FindByIdAsync(targetId.ToString()) ?? throw RequestProblem.Missing();
        var targetRoles = await users.GetRolesAsync(target);
        if (targetRoles.Any(AdminRoleNames.IsAdminLevel) && !actor.IsSuperAdmin)
            throw new RequestProblem(403, "Only a SuperAdmin can revoke an administrator session");
        await users.UpdateSecurityStampAsync(target);
        await RevokeTokensAsync(targetId, ct);
        await WriteAuditAsync(actor, "user.sessionsRevoked", "user", targetId.ToString(), new { target.Email }, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task DeleteUserAsync(AdminRequestContext actor, Guid targetId, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw new RequestProblem(403, "Only a SuperAdmin can delete an account");
        if (targetId == actor.Id) throw RequestProblem.Invalid("You cannot delete your own account.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.LockTransaction(SuperAdminGuardKey, ct);
        var target = await users.FindByIdAsync(targetId.ToString()) ?? throw RequestProblem.Missing();
        var targetRoles = await users.GetRolesAsync(target);
        if (targetRoles.Contains(AdminRoleNames.SuperAdmin)) await EnsureNotLastSuperAdminAsync(targetId, ct);
        var email = target.Email;
        await db.LockTransaction(targetId.ToString(), ct);
        var storageKeys = await db.Documents.AsNoTracking().Where(d => d.OwnerId == targetId).Select(d => d.StorageKey).ToListAsync(ct);
        var avatar = await db.Profiles.Where(p => p.UserId == targetId).Select(p => p.AvatarKey).SingleOrDefaultAsync(ct);
        if (avatar.HasValue) storageKeys.Add(avatar.Value.ToString());
        await WriteAuditAsync(actor, "user.deleted", "user", targetId.ToString(),
            new { Email = email, Roles = targetRoles.OrderBy(r => r).ToArray() }, ct);
        var result = await users.DeleteAsync(target);
        if (!result.Succeeded) throw RequestProblem.Conflict("The account could not be deleted.");
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        foreach (var key in storageKeys)
        {
            if (Guid.TryParse(key, out var fileId)) await files.DeleteAsync(fileId, ct);
        }
    }

    private bool EnabledProvider(IAiProvider provider) =>
        provider.Name != "gemini" || configuration.GetValue<bool>("AI:EnableGemini");

    private async Task EnsureNotLastSuperAdminAsync(Guid targetId, CancellationToken ct)
    {
        var others = await (from ur in db.UserRoles join r in db.Roles on ur.RoleId equals r.Id
                            join u in db.Users on ur.UserId equals u.Id
                            where r.Name == AdminRoleNames.SuperAdmin && ur.UserId != targetId && u.DisabledAt == null && u.EmailConfirmed
                            select ur.UserId).Distinct().CountAsync(ct);
        if (others == 0) throw RequestProblem.Conflict("The platform must keep at least one SuperAdmin.");
    }

    private Task<int> RevokeTokensAsync(Guid owner, CancellationToken ct) => db.RefreshTokens
        .Where(t => t.OwnerId == owner && t.RevokedAt == null)
        .ExecuteUpdateAsync(update => update.SetProperty(t => t.RevokedAt, Now), ct);

    private async Task<Dictionary<string, int>> RoleCountsAsync(CancellationToken ct) =>
        await (from ur in db.UserRoles join r in db.Roles on ur.RoleId equals r.Id
               group ur by r.Name into g
               select new { Name = g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Name, x => x.Count, ct);

    private async Task<Dictionary<Guid, string[]>> RolesForAsync(Guid[] ids, CancellationToken ct)
    {
        if (ids.Length == 0) return [];
        var rows = await (from ur in db.UserRoles join r in db.Roles on ur.RoleId equals r.Id
                          where ids.Contains(ur.UserId)
                          select new { ur.UserId, Role = r.Name! }).ToListAsync(ct);
        return rows.GroupBy(r => r.UserId).ToDictionary(g => g.Key, g => g.Select(r => r.Role).OrderBy(r => r).ToArray());
    }

    private async Task<List<Guid>> RecipientsAsync(AnnouncementAudience audience, CancellationToken ct)
    {
        if (audience == AnnouncementAudience.All)
            return await db.Users.Where(u => u.DisabledAt == null).Select(u => u.Id).ToListAsync(ct);
        var roles = audience switch
        {
            AnnouncementAudience.Students => new[] { AdminRoleNames.Student },
            AnnouncementAudience.Teachers => new[] { AdminRoleNames.Teacher },
            _ => AdminRoleNames.AdminLevel
        };
        return await (from ur in db.UserRoles join r in db.Roles on ur.RoleId equals r.Id
                      join u in db.Users on ur.UserId equals u.Id
                      where roles.Contains(r.Name!) && u.DisabledAt == null
                      select u.Id).Distinct().ToListAsync(ct);
    }

    private async Task<AdminAnnouncementDto> AnnouncementAsync(Guid id, CancellationToken ct) =>
        await db.Announcements.AsNoTracking().Where(a => a.Id == id)
            .Select(a => new AdminAnnouncementDto(a.Id, a.Title, a.Body, a.Audience, a.Status, a.CreatedAt, a.UpdatedAt,
                a.PublishedAt, db.Users.Where(u => u.Id == a.CreatedBy).Select(u => u.Email!).FirstOrDefault() ?? "unknown"))
            .SingleOrDefaultAsync(ct) ?? throw RequestProblem.Missing();

    private async Task WriteAuditAsync(AdminRequestContext actor, string action, string targetType, string? targetId,
        object? details, CancellationToken ct)
    {
        var email = await db.Users.AsNoTracking().Where(u => u.Id == actor.Id).Select(u => u.Email).SingleOrDefaultAsync(ct) ?? "";
        db.AdminAudit.Add(new AdminAuditLog
        {
            ActorId = actor.Id, ActorEmail = email, Action = action, TargetType = targetType, TargetId = targetId,
            Details = details is null ? null : JsonSerializer.Serialize(details),
            IpAddress = actor.IpAddress, UserAgent = actor.UserAgent is { Length: > 300 } ? actor.UserAgent[..300] : actor.UserAgent
        });
    }

    private static IReadOnlyList<string> PermissionsFor(string role) =>
        PermissionCatalog.Where(p => p.Roles.Contains(role)).Select(p => p.Key).ToArray();

    private static readonly IReadOnlyList<AdminPermissionDto> PermissionCatalog =
    [
        new("learning.workspace", "Personal learning workspace", "Subjects, concepts, planner and analytics scoped to the signed-in account.",
            [AdminRoleNames.Student, AdminRoleNames.Teacher, AdminRoleNames.Administrator, AdminRoleNames.SuperAdmin]),
        new("learning.assessments", "Assessments and flashcards", "Take adaptive assessments, generate study material and review cards.",
            [AdminRoleNames.Student, AdminRoleNames.Teacher, AdminRoleNames.Administrator, AdminRoleNames.SuperAdmin]),
        new("learning.tutor", "AI tutor", "Ask grounded questions against the account's own documents.",
            [AdminRoleNames.Student, AdminRoleNames.Teacher, AdminRoleNames.Administrator, AdminRoleNames.SuperAdmin]),
        new("feedback.submit", "Submit feedback", "Send product feedback to the administration queue.",
            [AdminRoleNames.Student, AdminRoleNames.Teacher, AdminRoleNames.Administrator, AdminRoleNames.SuperAdmin]),
        new("teacher.classrooms", "Classrooms", "Approved teachers can create classrooms, assign assessments and review submissions.",
            [AdminRoleNames.Teacher]),
        new("admin.teacherApplications", "Teacher applications", "Review applications and grant or revoke teacher access.",
            [AdminRoleNames.SuperAdmin]),
        new("admin.users.read", "View accounts", "Search accounts and inspect their roles, activity and platform usage.",
            AdminRoleNames.AdminLevel),
        new("admin.users.manage", "Manage non-admin accounts", "Suspend, activate, revoke sessions and manage Student access.",
            AdminRoleNames.AdminLevel),
        new("admin.roles.read", "View roles and permissions", "Inspect the permission matrix and role membership counts.",
            AdminRoleNames.AdminLevel),
        new("admin.teachers", "Teacher oversight", "Review classrooms, rosters and assessment assignment load per teacher.",
            AdminRoleNames.AdminLevel),
        new("admin.ai", "AI usage monitoring", "Inspect request volume, failure rate and token usage. Provider credentials are never exposed.",
            AdminRoleNames.AdminLevel),
        new("admin.documents", "Documents and learning", "Inspect aggregate document pipeline health and recent processing failures.",
            AdminRoleNames.AdminLevel),
        new("admin.health", "System health", "Read database, migration, worker, storage and provider readiness signals.",
            AdminRoleNames.AdminLevel),
        new("admin.audit", "Audit log", "Read the immutable administrative action log.",
            AdminRoleNames.AdminLevel),
        new("admin.announcements", "Announcements", "Create, publish, archive and delete platform announcements.",
            AdminRoleNames.AdminLevel),
        new("admin.feedback", "Feedback queue", "Triage student feedback and record resolutions.",
            AdminRoleNames.AdminLevel),
        new("admin.users.admins", "Manage administrators", "Grant or remove Administrator/SuperAdmin roles, delete accounts and revoke admin sessions.",
            [AdminRoleNames.SuperAdmin]),
        new("admin.settings", "Platform settings", "Change validated platform-wide settings such as registration availability.",
            [AdminRoleNames.SuperAdmin]),
        new("admin.provisioning", "SuperAdmin bootstrap", "Run the one-time operator provisioning command when no SuperAdmin exists.",
            [AdminRoleNames.SuperAdmin])
    ];

    private sealed record UserRow(Guid Id, string Email, string UserName, DateTimeOffset? DisabledAt, DateTimeOffset CreatedAt,
        string DisplayName, DateTimeOffset? LastLoginAt, int Documents, int AiRequests30d, Guid? AvatarKey, PlanTier Plan);

    private async Task<(int Document, int Intelligence, int Embedding)> BacklogsAsync(bool canConnect, CancellationToken ct)
    {
        if (!canConnect) return (0, 0, 0);
        try
        {
            // Job rows intentionally survive completion (they carry retry state), so backlog is measured from the
            // work that is actually outstanding rather than from job-row existence.
            return (
                await db.Documents.CountAsync(d => d.Status == DocumentStatus.Pending || d.Status == DocumentStatus.Processing, ct),
                await db.Documents.CountAsync(d => d.IntelligenceStatus == DocumentIntelligenceStatus.Pending ||
                    d.IntelligenceStatus == DocumentIntelligenceStatus.Processing, ct),
                await db.Chunks.CountAsync(c => c.Embedding == null, ct));
        }
        catch (Exception) { return (0, 0, 0); }
    }

    private async Task<AdminFeedbackDto> FeedbackItemAsync(Guid id, CancellationToken ct) =>
        await db.Feedback.AsNoTracking().Where(f => f.Id == id)
            .Select(f => new AdminFeedbackDto(f.Id, f.OwnerId, f.OwnerEmail, f.Category, f.Status, f.Subject, f.Message,
                f.Rating, f.AdminNote, f.CreatedAt, f.UpdatedAt, f.HandledAt,
                f.HandledBy == null ? null : db.Users.Where(u => u.Id == f.HandledBy).Select(u => u.Email!).FirstOrDefault()))
            .SingleOrDefaultAsync(ct) ?? throw RequestProblem.Missing();
}
