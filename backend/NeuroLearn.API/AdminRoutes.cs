using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using NeuroLearn.Application;
using NeuroLearn.Domain;
using NeuroLearn.Infrastructure;

namespace NeuroLearn.API;

public sealed record AdminRoleUpdate([Required, MinLength(1), MaxLength(4)] string[] Roles);
public sealed record AdminStatusUpdate(bool Suspended);
public sealed record AdminAnnouncementInput([Required, StringLength(120, MinimumLength = 3)] string Title,
    [Required, StringLength(6000, MinimumLength = 3)] string Body, AnnouncementAudience Audience);
public sealed record AdminFeedbackInput(FeedbackStatus Status, [StringLength(1000)] string? AdminNote);
public sealed record AdminSettingsUpdate([Required] Dictionary<string, string> Values);
public sealed record AdminPlanUpdate(PlanTier Plan);
public sealed record StudentFeedbackInput(FeedbackCategory Category, [Required, StringLength(140, MinimumLength = 3)] string Subject,
    [Required, StringLength(4000, MinimumLength = 3)] string Message, [Range(1, 5)] int? Rating);

public static class AdminRoutes
{
    public static void MapAdmin(this WebApplication app)
    {
        var group = app.MapGroup("/api/v1/admin").WithTags("Administration").RequireAuthorization("admin");
        group.MapGet("/context", async (HttpContext http, PlatformSettings settings, CancellationToken ct) => new
        {
            platformName = await settings.PlatformNameAsync(ct),
            supportEmail = await settings.GetAsync(PlatformSettingCatalog.SupportEmail, ct),
            roles = http.User.FindAll("role").Select(claim => claim.Value).OrderBy(role => role).ToArray(),
            generatedAt = DateTimeOffset.UtcNow
        });

        group.MapGet("/overview", (AdminService admin, CancellationToken ct) => admin.OverviewAsync(ct));
        group.MapGet("/users", (string? search, string? role, string? status, int? offset, int? limit, AdminService admin,
            CancellationToken ct) => admin.UsersAsync(search, role, status, offset ?? 0, limit ?? 25, ct));
        group.MapGet("/users/{id:guid}", (Guid id, AdminService admin, CancellationToken ct) => admin.UserAsync(id, ct));
        group.MapPut("/users/{id:guid}/roles", (Guid id, AdminRoleUpdate input, HttpContext http, AdminService admin,
            CancellationToken ct) => admin.SetRolesAsync(Actor(http), id, input.Roles, ct));
        group.MapPatch("/users/{id:guid}/status", (Guid id, AdminStatusUpdate input, HttpContext http, AdminService admin,
            CancellationToken ct) => admin.SetStatusAsync(Actor(http), id, input.Suspended, ct));
        group.MapPost("/users/{id:guid}/sessions/revoke", async (Guid id, HttpContext http, AdminService admin, CancellationToken ct) =>
        {
            await admin.RevokeSessionsAsync(Actor(http), id, ct);
            return Results.NoContent();
        });
        group.MapDelete("/users/{id:guid}", async (Guid id, HttpContext http, AdminService admin, CancellationToken ct) =>
        {
            await admin.DeleteUserAsync(Actor(http), id, ct);
            return Results.NoContent();
        }).RequireAuthorization("superAdmin");

        group.MapGet("/roles", (AdminService admin, CancellationToken ct) => admin.RolesAsync(ct));
        group.MapGet("/teachers", (AdminService admin, CancellationToken ct) => admin.TeachersAsync(ct));
        group.MapGet("/teacher-applications", async (string? status, TeacherApplications applications, CancellationToken ct) =>
            new { items = await applications.ListAsync(status, ct) }).RequireAuthorization("superAdmin");
        group.MapPost("/teacher-applications/{id:guid}/approve", (Guid id, AdminTeacherDecisionInput input, HttpContext http,
            TeacherApplications applications, CancellationToken ct) => applications.ApproveAsync(Actor(http), id, input.Note, ct)).RequireAuthorization("superAdmin");
        group.MapPost("/teacher-applications/{id:guid}/reject", (Guid id, AdminTeacherDecisionInput input, HttpContext http,
            TeacherApplications applications, CancellationToken ct) => applications.RejectAsync(Actor(http), id, input.Note, ct)).RequireAuthorization("superAdmin");
        group.MapPost("/users/{id:guid}/plan", async (Guid id, AdminPlanUpdate input, HttpContext http, PlanService plans, CancellationToken ct) =>
        {
            var plan = await plans.SetPlanAsync(Actor(http), id, input.Plan, ct);
            return new { plan = plan == PlanTier.Pro ? "pro" : "free" };
        });
        group.MapGet("/ai/usage", (int? days, AdminService admin, CancellationToken ct) => admin.AiUsageAsync(days ?? 30, ct));
        group.MapGet("/documents", (AdminService admin, CancellationToken ct) => admin.DocumentsAsync(ct));
        group.MapGet("/health", (AdminService admin, CancellationToken ct) => admin.HealthAsync(ct));
        group.MapGet("/audit", (string? action, string? targetType, string? targetId, int? offset, int? limit, AdminService admin,
            CancellationToken ct) => AuditAsync(admin, action, targetType, targetId, offset ?? 0, limit ?? 30, ct));

        group.MapGet("/announcements", async (int? offset, int? limit, AdminService admin, CancellationToken ct) =>
        {
            var (items, total, published, drafts) = await admin.AnnouncementsAsync(offset ?? 0, limit ?? 25, ct);
            return new { items, total, offset = offset ?? 0, limit = limit ?? 25, published, drafts };
        });
        group.MapPost("/announcements", async (AdminAnnouncementInput input, HttpContext http, AdminService admin,
            CancellationToken ct) =>
        {
            var item = await admin.CreateAnnouncementAsync(Actor(http), input.Title, input.Body, input.Audience, ct);
            return Results.Created($"/api/v1/admin/announcements/{item.Id}", item);
        });
        group.MapPut("/announcements/{id:guid}", (Guid id, AdminAnnouncementInput input, HttpContext http, AdminService admin,
            CancellationToken ct) => admin.UpdateAnnouncementAsync(Actor(http), id, input.Title, input.Body, input.Audience, ct));
        group.MapPost("/announcements/{id:guid}/publish", (Guid id, HttpContext http, AdminService admin,
            CancellationToken ct) => admin.PublishAnnouncementAsync(Actor(http), id, ct));
        group.MapPost("/announcements/{id:guid}/archive", (Guid id, HttpContext http, AdminService admin,
            CancellationToken ct) => admin.ArchiveAnnouncementAsync(Actor(http), id, ct));
        group.MapDelete("/announcements/{id:guid}", async (Guid id, HttpContext http, AdminService admin, CancellationToken ct) =>
        {
            await admin.DeleteAnnouncementAsync(Actor(http), id, ct);
            return Results.NoContent();
        });

        group.MapGet("/feedback", async (string? status, int? offset, int? limit, AdminService admin, CancellationToken ct) =>
        {
            var (items, total, open, resolved) = await admin.FeedbackAsync(status, offset ?? 0, limit ?? 25, ct);
            return new { items, total, offset = offset ?? 0, limit = limit ?? 25, open, resolved };
        });
        group.MapPatch("/feedback/{id:guid}", (Guid id, AdminFeedbackInput input, HttpContext http, AdminService admin,
            CancellationToken ct) => admin.UpdateFeedbackAsync(Actor(http), id, input.Status, input.AdminNote, ct));

        group.MapGet("/settings", (AdminService admin, CancellationToken ct) => admin.SettingsAsync(ct));
        group.MapPut("/settings", (AdminSettingsUpdate input, HttpContext http, AdminService admin, CancellationToken ct) =>
            admin.UpdateSettingsAsync(Actor(http), input.Values, ct)).RequireAuthorization("superAdmin");

        // Signed-in workspace additions. They live here (rather than in ExtraRoutes) because they share the admin
        // service, but they are deliberately outside the /admin group and only require a normal session.
        app.MapPost("/api/v1/feedback", async (StudentFeedbackInput input, HttpContext http, UserManager<User> users,
            AdminService admin, CancellationToken ct) =>
        {
            var owner = http.User.Owner();
            var user = await users.FindByIdAsync(owner.ToString()) ?? throw new RequestProblem(401, "Invalid session");
            var item = await admin.SubmitFeedbackAsync(owner, user.Email ?? "", input.Category, input.Subject, input.Message,
                input.Rating, ct);
            return Results.Created($"/api/v1/feedback/{item.Id}", item);
        }).RequireAuthorization().WithTags("Feedback");
        app.MapGet("/api/v1/announcements", (HttpContext http, AdminService admin, CancellationToken ct) =>
            admin.AnnouncementsForUserAsync(http.User.Owner(), ct)).RequireAuthorization().WithTags("Announcements");
    }

    private static async Task<object> AuditAsync(AdminService admin, string? action, string? targetType, string? targetId,
        int offset, int limit, CancellationToken ct)
    {
        var (items, total) = await admin.AuditAsync(action, targetType, targetId, offset, limit, ct);
        return new { items, total, offset, limit };
    }

    private static AdminRequestContext Actor(HttpContext http) => new(http.User.Owner(),
        http.User.FindAll("role").Select(claim => claim.Value).ToArray(),
        http.Connection.RemoteIpAddress?.ToString(), http.Request.Headers.UserAgent.ToString());
}
