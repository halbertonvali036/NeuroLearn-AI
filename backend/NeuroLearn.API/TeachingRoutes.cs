using NeuroLearn.Infrastructure;

namespace NeuroLearn.API;

/// <summary>
/// Teacher onboarding endpoints for signed-in learners. Submitting an application never grants any role; only an
/// administrator approving it (see <see cref="AdminRoutes"/>) grants the Teacher role.
/// </summary>
public static class TeachingRoutes
{
    public static void MapTeaching(this RouteGroupBuilder root)
    {
        var applications = root.MapGroup("/teacher-applications").WithTags("Teacher onboarding");
        root.MapGet("/teacher-application", (HttpContext http, TeacherApplications service, CancellationToken ct) =>
            service.MineAsync(http.User.Owner(), ct));
        applications.MapPost("", async (TeacherApplicationInput input, HttpContext http, TeacherApplications service, CancellationToken ct) =>
        {
            var created = await service.SubmitAsync(http.User.Owner(), input, ct);
            return Results.Created($"/api/v1/teacher-applications/{created.Id}", created);
        });
        applications.MapDelete("/{id:guid}", async (Guid id, HttpContext http, TeacherApplications service, CancellationToken ct) =>
        {
            await service.WithdrawAsync(http.User.Owner(), id, ct);
            return Results.NoContent();
        });
    }
}
