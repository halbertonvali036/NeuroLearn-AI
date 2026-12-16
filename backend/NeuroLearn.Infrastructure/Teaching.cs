using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using NeuroLearn.Application;
using NeuroLearn.Domain;

namespace NeuroLearn.Infrastructure;

public sealed record TeacherApplicationInput(
    [Required, StringLength(120, MinimumLength = 2)] string FullName,
    [Required, StringLength(160, MinimumLength = 2)] string Institution,
    [Required, StringLength(120, MinimumLength = 2)] string SubjectArea,
    [Required, StringLength(2000, MinimumLength = 20)] string Motivation);

public sealed record AdminTeacherDecisionInput([StringLength(500)] string? Note);

public sealed record TeacherApplicationDto(Guid Id, Guid UserId, string Email, string AccountName, string FullName,
    string Institution, string SubjectArea, string Motivation, string Status, string? ReviewNote,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, DateTimeOffset? ReviewedAt, string? ReviewedByEmail);

/// <summary>
/// Teacher onboarding workflow. A learner submits an application as themselves; nothing about their roles or
/// permissions changes until a SuperAdmin explicitly approves it. Approval is the only place in this service
/// that adds the Teacher role, it is audited, and it revokes refresh tokens so the next sign-in carries the new role.
/// </summary>
public sealed class TeacherApplications(LearningDb db, UserManager<User> users, TimeProvider clock)
{
    private DateTimeOffset Now => clock.GetUtcNow();

    internal static IQueryable<Guid> ActiveTeachers(LearningDb db) =>
        from ur in db.UserRoles
        join role in db.Roles on ur.RoleId equals role.Id
        join user in db.Users on ur.UserId equals user.Id
        where role.Name == AdminRoleNames.Teacher && user.DisabledAt == null &&
            db.TeacherApplications.Any(a => a.OwnerId == user.Id && a.Status == TeacherApplicationStatus.Approved)
        select user.Id;

    public async Task<object> MineAsync(Guid owner, CancellationToken ct)
    {
        var application = await db.TeacherApplications.AsNoTracking().Where(a => a.OwnerId == owner)
            .OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id).FirstOrDefaultAsync(ct);
        var isTeacher = await ActiveTeachers(db).ContainsAsync(owner, ct);
        return new { isTeacher, application = application is null ? null : ToDto(application, await EmailAsync(owner, ct), await AccountNameAsync(owner, ct)) };
    }

    public async Task<TeacherApplicationDto> SubmitAsync(Guid owner, TeacherApplicationInput input, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(owner, ct);
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == owner && u.DisabledAt == null, ct) ?? throw RequestProblem.Missing();
        if (await ActiveTeachers(db).ContainsAsync(owner, ct)) throw RequestProblem.Conflict("This account already has teacher access.");
        if (input.FullName.Trim().Length < 2 || input.Institution.Trim().Length < 2 ||
            input.SubjectArea.Trim().Length < 2 || input.Motivation.Trim().Length < 20)
            throw RequestProblem.Invalid("Provide complete application details.");
        var existing = await db.TeacherApplications.Where(a => a.OwnerId == owner)
            .OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id).FirstOrDefaultAsync(ct);
        if (existing is { Status: TeacherApplicationStatus.Pending })
        {
            existing.FullName = input.FullName.Trim(); existing.Institution = input.Institution.Trim();
            existing.SubjectArea = input.SubjectArea.Trim(); existing.Motivation = input.Motivation.Trim();
            existing.Email = user.Email ?? ""; existing.UpdatedAt = Now;
            db.Audit.Add(new() { OwnerId = owner, Action = "teacherApplication.updated" });
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return await GetDtoAsync(existing.Id, ct);
        }
        var row = new TeacherApplication
        {
            OwnerId = owner, FullName = input.FullName.Trim(), Email = user.Email ?? "", Institution = input.Institution.Trim(),
            SubjectArea = input.SubjectArea.Trim(), Motivation = input.Motivation.Trim(), Status = TeacherApplicationStatus.Pending,
            UpdatedAt = Now,
        };
        db.TeacherApplications.Add(row);
        db.Audit.Add(new() { OwnerId = owner, Action = "teacherApplication.submitted" });
        var reviewers = await (from link in db.UserRoles join role in db.Roles on link.RoleId equals role.Id
            join reviewer in db.Users on link.UserId equals reviewer.Id
            where role.Name == AdminRoleNames.SuperAdmin && reviewer.DisabledAt == null
            select link.UserId).ToListAsync(ct);
        foreach (var reviewer in reviewers) db.Notify(reviewer, "teacherApplication", row.FullName, row.Id);
        await db.CommitInbox(transaction, ct);
        return await GetDtoAsync(row.Id, ct);
    }

    public async Task WithdrawAsync(Guid owner, Guid id, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(owner, ct);
        var row = await db.TeacherApplications.SingleOrDefaultAsync(a => a.Id == id && a.OwnerId == owner, ct) ?? throw RequestProblem.Missing();
        if (row.Status != TeacherApplicationStatus.Pending) throw RequestProblem.Conflict("Only a pending application can be withdrawn.");
        row.Status = TeacherApplicationStatus.Withdrawn; row.UpdatedAt = Now;
        db.Audit.Add(new() { OwnerId = owner, Action = "teacherApplication.withdrawn" });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<IReadOnlyList<TeacherApplicationDto>> ListAsync(string? status, CancellationToken ct)
    {
        var query = db.TeacherApplications.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<TeacherApplicationStatus>(status, true, out var parsed)) throw RequestProblem.Invalid("Unknown application status.");
            query = query.Where(a => a.Status == parsed);
        }
        var rows = await query.OrderBy(a => a.Status == TeacherApplicationStatus.Pending ? 0 : 1).ThenByDescending(a => a.CreatedAt).Take(200).ToListAsync(ct);
        var ownerIds = rows.Select(r => r.OwnerId).Distinct().ToArray();
        var accounts = await db.Users.AsNoTracking().Where(u => ownerIds.Contains(u.Id))
            .Select(u => new { u.Id, u.Email }).ToDictionaryAsync(u => u.Id, u => u.Email ?? "", ct);
        var names = await db.Profiles.AsNoTracking().Where(p => ownerIds.Contains(p.UserId))
            .Select(p => new { p.UserId, p.Name }).ToDictionaryAsync(p => p.UserId, p => p.Name, ct);
        var reviewerIds = rows.Where(r => r.ReviewedBy.HasValue).Select(r => r.ReviewedBy!.Value).Distinct().ToArray();
        var reviewers = await db.Users.AsNoTracking().Where(u => reviewerIds.Contains(u.Id))
            .Select(u => new { u.Id, u.Email }).ToDictionaryAsync(u => u.Id, u => u.Email ?? "", ct);
        return rows.Select(r => ToDto(r,
            accounts.GetValueOrDefault(r.OwnerId, r.Email), names.GetValueOrDefault(r.OwnerId, ""),
            r.ReviewedBy is { } rid ? reviewers.GetValueOrDefault(rid) : null)).ToArray();
    }

    public async Task<TeacherApplicationDto> ApproveAsync(AdminRequestContext actor, Guid id, string? note, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw new RequestProblem(403, "Only a SuperAdmin can approve teacher applications.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var existing = await db.TeacherApplications.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id, ct) ?? throw RequestProblem.Missing();
        await db.LockTransaction(existing.OwnerId.ToString(), ct);
        var row = await db.TeacherApplications.SingleAsync(a => a.Id == id, ct);
        if (row.Status != TeacherApplicationStatus.Pending) throw RequestProblem.Conflict("Only a pending application can be approved.");
        var target = await users.FindByIdAsync(row.OwnerId.ToString()) ?? throw RequestProblem.Missing();
        if (target.DisabledAt.HasValue) throw RequestProblem.Conflict("The applicant's account is suspended.");
        if (!await users.IsInRoleAsync(target, "Teacher"))
        {
            var result = await users.AddToRoleAsync(target, "Teacher");
            if (!result.Succeeded) throw RequestProblem.Conflict("The Teacher role could not be granted.");
        }
        // Role claims live in the access token, so existing refresh tokens are revoked and the applicant signs
        // in again to receive the Teacher role. The approval itself is committed atomically with the role grant.
        if (!(await users.UpdateSecurityStampAsync(target)).Succeeded)
            throw RequestProblem.Conflict("Could not refresh the applicant's access.");
        await db.RefreshTokens.Where(t => t.OwnerId == row.OwnerId && t.RevokedAt == null)
            .ExecuteUpdateAsync(update => update.SetProperty(t => t.RevokedAt, Now), ct);
        row.Status = TeacherApplicationStatus.Approved;
        row.ReviewNote = Clean(note); row.ReviewedBy = actor.Id; row.ReviewedAt = Now; row.UpdatedAt = Now;
        await WriteAdminAuditAsync(actor, "teacherApplication.approved", row, new { row.ReviewNote }, ct);
        db.Notify(row.OwnerId, "teacherApproved", row.SubjectArea, row.Id);
        await db.CommitInbox(transaction, ct);
        return await GetDtoAsync(row.Id, ct);
    }

    public async Task<TeacherApplicationDto> RejectAsync(AdminRequestContext actor, Guid id, string? note, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw new RequestProblem(403, "Only a SuperAdmin can reject teacher applications.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var existing = await db.TeacherApplications.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id, ct) ?? throw RequestProblem.Missing();
        await db.LockTransaction(existing.OwnerId.ToString(), ct);
        var row = await db.TeacherApplications.SingleAsync(a => a.Id == id, ct);
        if (row.Status != TeacherApplicationStatus.Pending) throw RequestProblem.Conflict("Only a pending application can be rejected.");
        row.Status = TeacherApplicationStatus.Rejected;
        row.ReviewNote = Clean(note); row.ReviewedBy = actor.Id; row.ReviewedAt = Now; row.UpdatedAt = Now;
        await WriteAdminAuditAsync(actor, "teacherApplication.rejected", row, new { row.ReviewNote }, ct);
        db.Notify(row.OwnerId, "teacherRejected", row.SubjectArea, row.Id);
        await db.CommitInbox(transaction, ct);
        return await GetDtoAsync(row.Id, ct);
    }

    private async Task<TeacherApplicationDto> GetDtoAsync(Guid id, CancellationToken ct)
    {
        var row = await db.TeacherApplications.AsNoTracking().SingleAsync(a => a.Id == id, ct);
        var email = await EmailAsync(row.OwnerId, ct);
        var name = await AccountNameAsync(row.OwnerId, ct);
        string? reviewer = null;
        if (row.ReviewedBy is { } rid)
            reviewer = await db.Users.AsNoTracking().Where(u => u.Id == rid).Select(u => u.Email).SingleOrDefaultAsync(ct);
        return ToDto(row, email, name, reviewer);
    }

    private Task<string> EmailAsync(Guid owner, CancellationToken ct) =>
        db.Users.AsNoTracking().Where(u => u.Id == owner).Select(u => u.Email ?? "").SingleAsync(ct);

    private Task<string> AccountNameAsync(Guid owner, CancellationToken ct) =>
        db.Profiles.AsNoTracking().Where(p => p.UserId == owner).Select(p => p.Name).SingleAsync(ct);

    private static string? Clean(string? note) => string.IsNullOrWhiteSpace(note) ? null : note.Trim();

    private static TeacherApplicationDto ToDto(TeacherApplication a, string email, string accountName, string? reviewerEmail = null) =>
        new(a.Id, a.OwnerId, email, accountName, a.FullName, a.Institution, a.SubjectArea, a.Motivation, a.Status.ToString(),
            a.ReviewNote, a.CreatedAt, a.UpdatedAt, a.ReviewedAt, reviewerEmail);

    private async Task WriteAdminAuditAsync(AdminRequestContext actor, string action, TeacherApplication row, object details, CancellationToken ct)
    {
        var actorEmail = await db.Users.AsNoTracking().Where(u => u.Id == actor.Id).Select(u => u.Email ?? "").SingleOrDefaultAsync(ct);
        db.AdminAudit.Add(new AdminAuditLog
        {
            ActorId = actor.Id, ActorEmail = actorEmail ?? "", Action = action, TargetType = "teacherApplication",
            TargetId = row.Id.ToString(), Details = System.Text.Json.JsonSerializer.Serialize(new
            {
                row.OwnerId, row.Email, row.FullName, row.Institution, row.SubjectArea, details
            }),
            IpAddress = actor.IpAddress, UserAgent = actor.UserAgent is { Length: > 300 } ? actor.UserAgent[..300] : actor.UserAgent,
        });
    }
}
