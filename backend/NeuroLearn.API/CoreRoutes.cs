using Microsoft.EntityFrameworkCore;
using NeuroLearn.Application;
using NeuroLearn.Infrastructure;

namespace NeuroLearn.API;

public record ArchiveInput(bool Archived);

public static class CoreRoutes
{
    public static void MapCore(this RouteGroupBuilder root)
    {
        var account = root.MapGroup("").WithTags("Workspace");
        account.MapGet("/workspace", (HttpContext http, WorkspaceService service, CancellationToken ct) => service.Workspace(http.User.Owner(), ct));
        account.MapGet("/account/plan", (HttpContext http, PlanService plans, CancellationToken ct) => plans.GetAsync(http.User.Owner(), ct));
        account.MapPut("/profile/avatar", async Task<IResult> (HttpContext http, ProfileAvatars avatars, CancellationToken ct) =>
        {
            if (!http.Request.HasFormContentType) return Results.Problem(statusCode: 415, title: "Use multipart/form-data");
            var form = await http.Request.ReadFormAsync(ct);
            if (form.Files.Count != 1 || form.Files[0] is not { } file) throw RequestProblem.Invalid("Attach one image file.");
            if (file.Length <= 0) throw RequestProblem.Invalid("Choose an image file to upload.");
            if (file.Length > ProfileAvatars.MaxBytes) throw RequestProblem.Invalid("Profile pictures must be 2 MB or smaller.");
            await using var stream = file.OpenReadStream();
            var key = await avatars.UploadAsync(http.User.Owner(), stream, ct);
            return Results.Ok(new { hasAvatar = true, avatarVersion = key.ToString("N") });
        }).RequireRateLimiting("uploads").WithTags("Profile");
        account.MapDelete("/profile/avatar", async (HttpContext http, ProfileAvatars avatars, CancellationToken ct) =>
        {
            await avatars.RemoveAsync(http.User.Owner(), ct);
            return Results.NoContent();
        }).RequireRateLimiting("uploads").WithTags("Profile");
        account.MapGet("/profile/avatar/{userId:guid}", async (Guid userId, HttpContext http, ProfileAvatars avatars, CancellationToken ct) =>
        {
            // Any signed-in account may view a profile picture by user id; pictures are non-sensitive by design and
            // the owning account controls upload/removal. No email, role or plan data is exposed here.
            var key = await avatars.AvatarKeyAsync(userId, ct) ?? throw RequestProblem.Missing();
            var (stream, contentType) = await avatars.OpenAsync(key, ct);
            http.Response.Headers.CacheControl = "private, no-store";
            http.Response.Headers.XContentTypeOptions = "nosniff";
            http.Response.Headers.ETag = $"\"{key:N}\"";
            return Results.Stream(stream, contentType);
        }).WithTags("Profile");
        account.MapGet("/profile", (HttpContext http, WorkspaceService service, CancellationToken ct) => service.Profile(http.User.Owner(), ct));
        account.MapGet("/profile/sessions", (HttpContext http, WorkspaceService service, CancellationToken ct) =>
            service.ActiveSessions(http.User.Owner(), http.User.Family(), ct));
        account.MapDelete("/profile/sessions/{id:guid}", async (Guid id, HttpContext http, Sessions sessions, CancellationToken ct) =>
        {
            if (id == http.User.Family()) throw RequestProblem.Invalid("Use sign out to end your current session.");
            await sessions.Logout(http.User.Owner(), id, ct);
            return Results.NoContent();
        });
        account.MapPut("/profile", (ProfileDto input, HttpContext http, WorkspaceService service, CancellationToken ct) => service.SaveProfile(http.User.Owner(), input, ct));
        account.MapGet("/preferences", (HttpContext http, WorkspaceService service, CancellationToken ct) => service.Preferences(http.User.Owner(), ct));
        account.MapPut("/preferences", (PreferencesDto input, HttpContext http, WorkspaceService service, CancellationToken ct) => service.SavePreferences(http.User.Owner(), input, ct));
        account.MapGet("/dashboard", (HttpContext http, WorkspaceService service, CancellationToken ct) => service.Dashboard(http.User.Owner(), ct));
        account.MapGet("/analytics", (int? days, HttpContext http, WorkspaceService service, CancellationToken ct) => service.Analytics(http.User.Owner(), Math.Clamp(days ?? 30, 1, 90), ct));

        var subjects = root.MapGroup("/subjects").WithTags("Curriculum");
        subjects.MapGet("", (int? offset, int? limit, bool? includeArchived, string? search, HttpContext http, CurriculumService service, CancellationToken ct) =>
            service.List(http.User.Owner(), Offset(offset), Limit(limit), includeArchived ?? false, search, ct));
        subjects.MapPost("", async (SubjectInput input, HttpContext http, CurriculumService service, CancellationToken ct) =>
        {
            var item = await service.SaveSubject(http.User.Owner(), null, input, ct);
            return Results.Created($"/api/v1/subjects/{item.Id}", item);
        });
        subjects.MapGet("/{id:guid}", async (Guid id, HttpContext http, CurriculumService service, CancellationToken ct) =>
            CurriculumService.ToDto(await service.RequireSubject(http.User.Owner(), id, ct, true)));
        subjects.MapPut("/{id:guid}", (Guid id, SubjectInput input, HttpContext http, CurriculumService service, CancellationToken ct) => service.SaveSubject(http.User.Owner(), id, input, ct));
        subjects.MapPatch("/{id:guid}/archive", (Guid id, ArchiveInput input, HttpContext http, CurriculumService service, CancellationToken ct) => service.Archive(http.User.Owner(), id, input.Archived, ct));
        subjects.MapDelete("/{id:guid}", async (Guid id, HttpContext http, CurriculumService service, CancellationToken ct) =>
        { await service.DeleteSubject(http.User.Owner(), id, ct); return Results.NoContent(); });
        subjects.MapGet("/{id:guid}/topics", async (Guid id, HttpContext http, CurriculumService service, CancellationToken ct) =>
        {
            await service.RequireSubject(http.User.Owner(), id, ct);
            return await service.OwnedTopics(http.User.Owner()).AsNoTracking().Where(t => t.SubjectId == id).OrderBy(t => t.Name)
                .Take(150).Select(t => new { t.Id, t.Name }).ToArrayAsync(ct);
        });
        subjects.MapPost("/{id:guid}/topics", async (Guid id, TopicInput input, HttpContext http, CurriculumService service, CancellationToken ct) =>
        {
            var topic = await service.SaveTopic(http.User.Owner(), id, null, input, ct);
            return Results.Created($"/api/v1/subjects/{id}/topics", new { topic.Id, topic.Name });
        });
        subjects.MapPut("/{id:guid}/topics/{topic:guid}", async (Guid id, Guid topic, TopicInput input, HttpContext http, CurriculumService service, CancellationToken ct) =>
        {
            var result = await service.SaveTopic(http.User.Owner(), id, topic, input, ct);
            return new { result.Id, result.Name };
        });
        subjects.MapGet("/{id:guid}/concepts", async (Guid id, HttpContext http, CurriculumService service, CancellationToken ct) =>
        {
            await service.RequireSubject(http.User.Owner(), id, ct);
            return await service.Catalog(http.User.Owner(), id, ct);
        });
        subjects.MapGet("/{id:guid}/concepts/{cid:guid}", async (Guid id, Guid cid, HttpContext http, CurriculumService service, CancellationToken ct) =>
            (await service.Catalog(http.User.Owner(), id, ct)).SingleOrDefault(c => c.Id == cid) ?? throw RequestProblem.Missing());
        subjects.MapPost("/{id:guid}/concepts", async (Guid id, ConceptInput input, HttpContext http, CurriculumService service, CancellationToken ct) =>
        {
            var item = await service.SaveConcept(http.User.Owner(), id, null, input, ct);
            return Results.Created($"/api/v1/subjects/{id}/concepts/{item.Id}", item);
        });
        subjects.MapPut("/{id:guid}/concepts/{cid:guid}", (Guid id, Guid cid, ConceptInput input, HttpContext http, CurriculumService service, CancellationToken ct) =>
            service.SaveConcept(http.User.Owner(), id, cid, input, ct));
        subjects.MapDelete("/{id:guid}/concepts/{cid:guid}", async (Guid id, Guid cid, HttpContext http, CurriculumService service, CancellationToken ct) =>
        { await service.DeleteConcept(http.User.Owner(), id, cid, ct); return Results.NoContent(); });
        subjects.MapGet("/{id:guid}/knowledge-map", async (Guid id, bool? weakOnly, HttpContext http, CurriculumService service, CancellationToken ct) =>
        {
            var owner = http.User.Owner();
            var subject = await service.RequireSubject(owner, id, ct);
            var concepts = await service.Catalog(owner, id, ct);
            var nodes = weakOnly == true ? concepts.Where(c => c.Mastery is < 50).ToArray() : concepts;
            var ids = nodes.Select(n => n.Id).ToHashSet();
            return new
            {
                Subject = CurriculumService.ToDto(subject), Nodes = nodes, List = nodes,
                Edges = nodes.SelectMany(n => n.Prerequisites.Where(ids.Contains).Select(parent => new { Id = $"{parent}-{n.Id}", Source = parent, Target = n.Id })),
                Recommendations = CurriculumService.Recommendations(concepts)
            };
        });
        subjects.MapGet("/{id:guid}/learning-path", async (Guid id, HttpContext http, CurriculumService service, CancellationToken ct) =>
        {
            await service.RequireSubject(http.User.Owner(), id, ct);
            return await service.GetAsync(http.User.Owner(), id, ct);
        });
        subjects.MapGet("/{id:guid}/learning-path/explain", async (Guid id, HttpContext http, CurriculumService service,
            IKnowledgeGapExplanationService explainer, CancellationToken ct) =>
        {
            await service.RequireSubject(http.User.Owner(), id, ct);
            return new { Explanation = await explainer.ExplainAsync(http.User.Owner(), id, ct) };
        });
        subjects.MapGet("/{id:guid}/progress", async (Guid id, HttpContext http, CurriculumService service, CancellationToken ct) =>
        {
            await service.RequireSubject(http.User.Owner(), id, ct);
            var nodes = await service.Catalog(http.User.Owner(), id, ct);
            return new { Concepts = nodes.Length, Assessed = nodes.Count(n => n.Mastery.HasValue), Mastery = nodes.Select(n => n.Mastery).Average() };
        });
        subjects.MapPost("/{id:guid}/questions", (Guid id, QuestionInput input, HttpContext http, AssessmentService service, CancellationToken ct) =>
            service.AddQuestion(http.User.Owner(), id, input, ct));
        subjects.MapPost("/{id:guid}/questions/generate", async (Guid id, QuizGenerationInput input, HttpContext http,
            IQuizGenerationService generator, AssessmentService assessment, LearningDb db, CancellationToken ct) =>
        {
            var owner = http.User.Owner();
            var generated = await generator.GenerateAsync(owner,
                new QuizGenerationRequest(id, input.ConceptId, input.Difficulty, input.DocumentId, input.Count), ct);
            var created = new List<PublicQuestion>();
            var skipped = 0;
            foreach (var question in generated)
            {
                var normalizedPrompt = question.Prompt.Trim().ToLower();
                var duplicate = await db.Questions.AnyAsync(q => q.ConceptId == question.ConceptId && q.Prompt.Trim().ToLower() == normalizedPrompt, ct);
                if (duplicate) { skipped++; continue; }
                try { created.Add(await assessment.AddQuestion(owner, id, question, ct)); }
                catch (RequestProblem) { skipped++; }
            }
            return new QuizGenerationResultDto(created.ToArray(), generated.Count, skipped);
        }).RequireRateLimiting("ai");
        root.MapGet("/subject-templates", () => TemplateService.Templates);
        root.MapPost("/subject-templates/{key}/copy", (string key, HttpContext http, TemplateService service, CancellationToken ct) =>
            service.Copy(http.User.Owner(), key, ct));

        var exams = root.MapGroup("/assessments").WithTags("Assessments");
        exams.MapPost("", async (AssessmentInput input, HttpContext http, AssessmentService service, CancellationToken ct) =>
        {
            var row = await service.Create(http.User.Owner(), input, ct);
            return Results.Created("/api/v1/assessments", new { row.Id, row.Title, row.SubjectId, row.ConceptId, row.Mode, row.Difficulty, row.QuestionLimit });
        });
        exams.MapPost("/sessions", async (StartRequest input, HttpContext http, AssessmentService service, CancellationToken ct) =>
        {
            var result = await service.Start(http.User.Owner(), input, ct);
            return Results.Created($"/api/v1/assessments/sessions/{result.SessionId}", result);
        });
        exams.MapGet("/sessions/{id:guid}", (Guid id, HttpContext http, AssessmentService service, CancellationToken ct) => service.Current(http.User.Owner(), id, ct));
        exams.MapPost("/sessions/{id:guid}/answers", (Guid id, AnswerRequest input, HttpContext http, AssessmentService service, CancellationToken ct) =>
            service.Answer(http.User.Owner(), id, input, ct));
        exams.MapGet("/results", (int? offset, int? limit, HttpContext http, AssessmentService service, CancellationToken ct) =>
            service.History(http.User.Owner(), Offset(offset), Limit(limit), ct));
        exams.MapGet("/results/{id:guid}", (Guid id, HttpContext http, AssessmentService service, CancellationToken ct) => service.Result(http.User.Owner(), id, ct));

        var planner = root.MapGroup("").WithTags("Study planner");
        planner.MapGet("/study-availability", (HttpContext http, PlannerService service, CancellationToken ct) => service.Availability(http.User.Owner(), ct));
        planner.MapPut("/study-availability", (AvailabilitySlot[] input, HttpContext http, PlannerService service, CancellationToken ct) => service.SaveAvailability(http.User.Owner(), input, ct));
        planner.MapGet("/tasks", (DateOnly start, DateOnly end, HttpContext http, PlannerService service, CancellationToken ct) => service.List(http.User.Owner(), start, end, ct));
        planner.MapPost("/tasks", async (TaskInput input, HttpContext http, PlannerService service, CancellationToken ct) =>
        {
            var result = await service.Save(http.User.Owner(), null, input, ct);
            return Results.Created("/api/v1/tasks", result);
        });
        planner.MapPut("/tasks/{id:guid}", (Guid id, TaskInput input, HttpContext http, PlannerService service, CancellationToken ct) => service.Save(http.User.Owner(), id, input, ct));
        planner.MapPut("/tasks/{id:guid}/completion", (Guid id, CompletionInput input, HttpContext http, PlannerService service, CancellationToken ct) => service.SetCompletion(http.User.Owner(), id, input.Done, ct));
        planner.MapDelete("/tasks/{id:guid}", async (Guid id, HttpContext http, PlannerService service, CancellationToken ct) =>
        { await service.Delete(http.User.Owner(), id, ct); return Results.NoContent(); });
        planner.MapPost("/plans", (PlanRequest input, HttpContext http, PlannerService service, CancellationToken ct) => service.Generate(http.User.Owner(), input, ct));
        // Explains an already-generated plan; intentionally separate from /plans so a slow/unconfigured AI call
        // can never block or fail plan generation itself.
        planner.MapPost("/plans/explain", async (PlanResult input, HttpContext http, IStudyPlanExplanationService explainer, CancellationToken ct) =>
            new { Explanation = await explainer.ExplainAsync(http.User.Owner(), input, ct) });
    }

    public static int Limit(int? limit) => Math.Clamp(limit ?? 30, 1, 100);
    public static int Offset(int? offset) => Math.Clamp(offset ?? 0, 0, 10000);
}
