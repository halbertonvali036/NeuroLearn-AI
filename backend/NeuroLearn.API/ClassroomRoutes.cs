using NeuroLearn.Infrastructure;

namespace NeuroLearn.API;

public static class ClassroomRoutes
{
    public static void MapClassrooms(this RouteGroupBuilder root)
    {
        var teacher = root.MapGroup("/teacher/classrooms").WithTags("Teacher classrooms").RequireAuthorization("classroomTeacher");
        teacher.MapPut("/{id:guid}/requests/{request:guid}", async (Guid id, Guid request, JoinDecision input, HttpContext http, Classrooms service, CancellationToken ct) =>
        { await service.Decide(http.User.Owner(), id, request, input, ct); return Results.NoContent(); });
        teacher.MapGet("", (HttpContext http, Classrooms service, CancellationToken ct) => service.List(http.User.Owner(), ct));
        teacher.MapPost("", (ClassroomInput input, HttpContext http, Classrooms service, CancellationToken ct) => service.Create(http.User.Owner(), input, ct));
        teacher.MapPut("/{id:guid}", (Guid id, ClassroomInput input, HttpContext http, Classrooms service, CancellationToken ct) =>
            service.Rename(http.User.Owner(), id, input, ct));
        teacher.MapDelete("/{id:guid}", async (Guid id, HttpContext http, Classrooms service, CancellationToken ct) =>
        { await service.Delete(http.User.Owner(), id, ct); return Results.NoContent(); });
        teacher.MapGet("/{id:guid}/roster", (Guid id, HttpContext http, Classrooms service, CancellationToken ct) => service.Roster(http.User.Owner(), id, ct));
        teacher.MapDelete("/{id:guid}/memberships/{studentId:guid}", async (Guid id, Guid studentId, HttpContext http, Classrooms service, CancellationToken ct) =>
        { await service.RemoveMember(http.User.Owner(), id, studentId, ct); return Results.NoContent(); });
        teacher.MapGet("/{id:guid}/assignments", (Guid id, HttpContext http, Classrooms service, CancellationToken ct) => service.TeacherAssignments(http.User.Owner(), id, ct));
        teacher.MapDelete("/{id:guid}/assignments/{assignmentId:guid}", async (Guid id, Guid assignmentId, HttpContext http, Classrooms service, CancellationToken ct) =>
        { await service.DeleteAssignment(http.User.Owner(), id, assignmentId, ct); return Results.NoContent(); });
        teacher.MapGet("/question-banks", (HttpContext http, Classrooms service, CancellationToken ct) => service.QuestionBanks(http.User.Owner(), ct));
        teacher.MapPost("/{id:guid}/memberships", async (Guid id, InviteInput input, HttpContext http, Classrooms service, CancellationToken ct) =>
        { await service.Invite(http.User.Owner(), id, input.StudentId, ct); return Results.NoContent(); }).RequireRateLimiting("invitations");
        teacher.MapPost("/{id:guid}/assignments", (Guid id, AssignmentInput input, HttpContext http, Classrooms service, CancellationToken ct) =>
            service.CreateAssignment(http.User.Owner(), id, input, ct));
        teacher.MapGet("/{id:guid}/progress", (Guid id, HttpContext http, Classrooms service, CancellationToken ct) => service.Progress(http.User.Owner(), id, ct));

        var member = root.MapGroup("/classrooms").WithTags("Classroom membership").RequireAuthorization();
        member.MapPost("/{id:guid}/requests", async (Guid id, HttpContext http, Classrooms service, CancellationToken ct) =>
        { await service.RequestJoin(http.User.Owner(), id, ct); return Results.NoContent(); }).RequireRateLimiting("invitations");
        member.MapGet("/memberships", (HttpContext http, Classrooms service, CancellationToken ct) => service.Memberships(http.User.Owner(), ct));
        member.MapPut("/{id:guid}/membership", async (Guid id, HttpContext http, Classrooms service, CancellationToken ct) =>
        { await service.Accept(http.User.Owner(), id, ct); return Results.NoContent(); });
        member.MapDelete("/{id:guid}/membership", async (Guid id, HttpContext http, Classrooms service, CancellationToken ct) =>
        { await service.Leave(http.User.Owner(), id, ct); return Results.NoContent(); });
        member.MapGet("/{id:guid}/assignments", (Guid id, HttpContext http, Classrooms service, CancellationToken ct) => service.Assignments(http.User.Owner(), id, ct));
        member.MapPost("/{id:guid}/assignments/{assignment:guid}/session", (Guid id, Guid assignment, HttpContext http, Classrooms service, CancellationToken ct) =>
            service.StartAssigned(http.User.Owner(), id, assignment, ct));
        member.MapPut("/{id:guid}/assignments/{assignment:guid}/completion", async (Guid id, Guid assignment, HttpContext http, Classrooms service, CancellationToken ct) =>
        { await service.Complete(http.User.Owner(), id, assignment, ct); return Results.NoContent(); });
    }
}
