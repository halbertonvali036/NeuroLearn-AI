using NeuroLearn.Infrastructure;

namespace NeuroLearn.API;

public static class ClassroomRoutes
{
    public static void MapClassrooms(this RouteGroupBuilder root)
    {
        var teacher = root.MapGroup("/teacher/classrooms").WithTags("Teacher classrooms").RequireAuthorization("classroomTeacher");
        teacher.MapGet("", (HttpContext http, Classrooms service, CancellationToken ct) => service.List(http.User.Owner(), ct));
        teacher.MapPost("", (ClassroomInput input, HttpContext http, Classrooms service, CancellationToken ct) => service.Create(http.User.Owner(), input, ct));
        teacher.MapPost("/{id:guid}/memberships", async (Guid id, InviteInput input, HttpContext http, Classrooms service, CancellationToken ct) =>
        { await service.Invite(http.User.Owner(), id, input.StudentId, ct); return Results.NoContent(); });
        teacher.MapPost("/{id:guid}/assignments", (Guid id, AssignmentInput input, HttpContext http, Classrooms service, CancellationToken ct) =>
            service.CreateAssignment(http.User.Owner(), id, input, ct));
        teacher.MapGet("/{id:guid}/progress", (Guid id, HttpContext http, Classrooms service, CancellationToken ct) => service.Progress(http.User.Owner(), id, ct));

        var member = root.MapGroup("/classrooms").WithTags("Classroom membership");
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
