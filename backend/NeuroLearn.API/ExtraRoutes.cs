using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using NeuroLearn.Application;
using NeuroLearn.Domain;
using NeuroLearn.Infrastructure;

namespace NeuroLearn.API;

public record ConversationInput([Required, StringLength(90)] string Title);
public record TutorInput([Required, StringLength(1000)] string Message, Guid ConversationId, Guid? ConceptId, Guid? DocumentId);

public static class ExtraRoutes
{
    public static void MapExtras(this RouteGroupBuilder root)
    {
        var docs = root.MapGroup("/documents").WithTags("Private documents");
        docs.MapGet("", (Guid? subjectId, int? offset, int? limit, HttpContext http, Documents service, CancellationToken ct) =>
            service.List(http.User.Owner(), subjectId, CoreRoutes.Offset(offset), CoreRoutes.Limit(limit), ct));
        docs.MapPost("", async (HttpContext http, Documents service, CancellationToken ct) =>
        {
            if (!http.Request.HasFormContentType) return Results.Problem(statusCode: 415, title: "Use multipart/form-data");
            var form = await http.Request.ReadFormAsync(ct);
            if (form.Files.Count != 1 || form.Files.GetFile("file") is not { } file || !Guid.TryParse(form["subjectId"], out var subject))
                throw RequestProblem.Invalid("Supply one file and a subjectId.");
            await using var stream = file.OpenReadStream();
            var document = await service.Upload(http.User.Owner(), subject, file.FileName, file.Length, stream, ct);
            return Results.Accepted($"/api/v1/documents/{document.Id}", document);
        }).Accepts<IFormFile>("multipart/form-data").RequireRateLimiting("uploads");
        docs.MapGet("/{id:guid}", (Guid id, HttpContext http, Documents service, CancellationToken ct) => service.Get(http.User.Owner(), id, ct));
        docs.MapGet("/{id:guid}/content", async (Guid id, HttpContext http, Documents service, CancellationToken ct) =>
        {
            var result = await service.Content(http.User.Owner(), id, ct);
            return Results.File(result.Stream, result.ContentType, result.Name);
        });
        docs.MapGet("/{id:guid}/sections", (Guid id, int? offset, int? limit, HttpContext http, Documents service, CancellationToken ct) =>
            service.Sections(http.User.Owner(), id, CoreRoutes.Offset(offset), Math.Min(20, CoreRoutes.Limit(limit)), ct));
        docs.MapPost("/{id:guid}/retry", (Guid id, HttpContext http, Documents service, CancellationToken ct) =>
            service.Retry(http.User.Owner(), id, ct)).RequireRateLimiting("uploads");
        docs.MapDelete("/{id:guid}", async (Guid id, HttpContext http, Documents service, CancellationToken ct) =>
        { await service.Delete(http.User.Owner(), id, ct); return Results.NoContent(); });
        docs.MapGet("/{id:guid}/intelligence", (Guid id, HttpContext http, Documents service, CancellationToken ct) =>
            service.Intelligence(http.User.Owner(), id, ct));
        docs.MapPost("/{id:guid}/intelligence/retry", (Guid id, HttpContext http, Documents service, CancellationToken ct) =>
            service.IntelligenceRetry(http.User.Owner(), id, ct)).RequireRateLimiting("uploads");
        docs.MapPost("/{id:guid}/concepts/confirm", (Guid id, ConfirmConceptsInput input, HttpContext http, Documents service, CancellationToken ct) =>
            service.ConfirmConcepts(http.User.Owner(), id, input, ct)).RequireRateLimiting("ai");
        root.MapGet("/subjects/{id:guid}/documents", (Guid id, int? offset, int? limit, HttpContext http, Documents service, CancellationToken ct) =>
            service.List(http.User.Owner(), id, CoreRoutes.Offset(offset), CoreRoutes.Limit(limit), ct)).WithTags("Private documents");

        var decks = root.MapGroup("/decks").WithTags("Flashcards");
        decks.MapGet("", (HttpContext http, Productivity service, CancellationToken ct) => service.Decks(http.User.Owner(), ct));
        decks.MapPost("", (DeckInput input, HttpContext http, Productivity service, CancellationToken ct) => service.SaveDeck(http.User.Owner(), null, input, ct));
        decks.MapPut("/{id:guid}", (Guid id, DeckInput input, HttpContext http, Productivity service, CancellationToken ct) => service.SaveDeck(http.User.Owner(), id, input, ct));
        decks.MapDelete("/{id:guid}", async (Guid id, HttpContext http, Productivity service, CancellationToken ct) =>
        { await service.DeleteDeck(http.User.Owner(), id, ct); return Results.NoContent(); });
        decks.MapGet("/{id:guid}/due", (Guid id, HttpContext http, Productivity service, CancellationToken ct) => service.Due(http.User.Owner(), id, ct));
        decks.MapPost("/{id:guid}/cards", (Guid id, CardInput input, HttpContext http, Productivity service, CancellationToken ct) => service.SaveCard(http.User.Owner(), id, null, input, ct));
        decks.MapPut("/{id:guid}/cards/{cid:guid}", (Guid id, Guid cid, CardInput input, HttpContext http, Productivity service, CancellationToken ct) => service.SaveCard(http.User.Owner(), id, cid, input, ct));
        decks.MapDelete("/{id:guid}/cards/{cid:guid}", async (Guid id, Guid cid, HttpContext http, Productivity service, CancellationToken ct) =>
        { await service.DeleteCard(http.User.Owner(), id, cid, ct); return Results.NoContent(); });
        decks.MapPost("/{id:guid}/cards/{cid:guid}/reviews", (Guid id, Guid cid, ReviewInput input, HttpContext http, Productivity service, CancellationToken ct) => service.Review(http.User.Owner(), id, cid, input, ct));
        decks.MapPost("/{id:guid}/cards/generate", async (Guid id, FlashcardGenerationInput input, HttpContext http,
            IFlashcardGenerationService generator, LearningDb db, CancellationToken ct) =>
        {
            var owner = http.User.Owner();
            if (!await db.Decks.AnyAsync(d => d.Id == id && d.OwnerId == owner, ct)) throw RequestProblem.Missing();
            var generated = await generator.GenerateAsync(owner, new FlashcardGenerationRequest(input.ConceptId, input.DocumentId, input.Count), ct);
            return generated.Select(c => new GeneratedFlashcardDto(c.Front, c.Back, c.ConceptId, c.SourceReference)).ToArray();
        }).RequireRateLimiting("ai");
        decks.MapPost("/{id:guid}/cards/confirm", async (Guid id, FlashcardConfirmInput input, HttpContext http, Productivity service, CancellationToken ct) =>
        {
            var owner = http.User.Owner();
            var saved = new List<CardDto>();
            foreach (var item in input.Items)
                saved.Add(await service.SaveCard(owner, id, null, new CardInput(item.Front, item.Back, item.ConceptId, item.SourceReference), ct));
            return saved.ToArray();
        });
        root.MapGet("/flashcard-reviews", (int? offset, int? limit, HttpContext http, Productivity service, CancellationToken ct) =>
            service.ReviewHistory(http.User.Owner(), CoreRoutes.Offset(offset), CoreRoutes.Limit(limit), ct)).WithTags("Flashcards");

        var focus = root.MapGroup("/focus-sessions").WithTags("Focus");
        focus.MapGet("", (HttpContext http, Productivity service, CancellationToken ct) => service.FocusHistory(http.User.Owner(), ct));
        focus.MapPost("", (FocusInput input, HttpContext http, Productivity service, CancellationToken ct) => service.StartFocus(http.User.Owner(), input, ct));
        focus.MapPut("/{id:guid}/state", (Guid id, FocusTransition input, HttpContext http, Productivity service, CancellationToken ct) =>
            service.Transition(http.User.Owner(), id, input.Status, ct));
        root.MapGet("/goals", (HttpContext http, Productivity service, CancellationToken ct) => service.Goals(http.User.Owner(), ct)).WithTags("Learning goals");
        root.MapPost("/goals", (GoalInput input, HttpContext http, Productivity service, CancellationToken ct) => service.SaveGoal(http.User.Owner(), null, input, ct)).WithTags("Learning goals");
        root.MapPut("/goals/{id:guid}", (Guid id, GoalInput input, HttpContext http, Productivity service, CancellationToken ct) => service.SaveGoal(http.User.Owner(), id, input, ct)).WithTags("Learning goals");

        var notifications = root.MapGroup("/notifications").WithTags("Notifications");
        notifications.MapGet("", (int? offset, int? limit, HttpContext http, Notifications service, CancellationToken ct) =>
            service.List(http.User.Owner(), CoreRoutes.Offset(offset), CoreRoutes.Limit(limit), ct));
        notifications.MapPut("/{id:guid}/read", async (Guid id, HttpContext http, Notifications service, CancellationToken ct) =>
        { await service.MarkRead(http.User.Owner(), id, ct); return Results.NoContent(); });
        notifications.MapPut("/read-all", async (HttpContext http, Notifications service, CancellationToken ct) =>
        { await service.MarkRead(http.User.Owner(), null, ct); return Results.NoContent(); });

        var tutor = root.MapGroup("/tutor").WithTags("Tutor");
        tutor.MapGet("/conversations", (HttpContext http, LearningDb db, CancellationToken ct) => db.Conversations.AsNoTracking()
            .Where(c => c.OwnerId == http.User.Owner()).OrderByDescending(c => c.CreatedAt).Take(100)
            .Select(c => new { c.Id, c.Title, c.CreatedAt }).ToArrayAsync(ct));
        tutor.MapPost("/conversations", async (ConversationInput input, HttpContext http, LearningDb db, CancellationToken ct) =>
        {
            var owner = http.User.Owner();
            await using var transaction = await db.LockOwner(owner, ct);
            if (await db.Conversations.CountAsync(c => c.OwnerId == owner, ct) >= 100) throw RequestProblem.Conflict("Tutor conversation limit reached.");
            var item = new TutorConversation { OwnerId = owner, Title = input.Title.Trim() };
            db.Conversations.Add(item);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return Results.Created($"/api/v1/tutor/conversations/{item.Id}/messages", new { item.Id, item.Title });
        });
        tutor.MapGet("/conversations/{id:guid}/messages", async (Guid id, int? offset, int? limit, HttpContext http, LearningDb db, CancellationToken ct) =>
        {
            if (!await db.Conversations.AnyAsync(c => c.Id == id && c.OwnerId == http.User.Owner(), ct)) throw RequestProblem.Missing();
            return await db.Messages.AsNoTracking().Where(m => m.ConversationId == id).OrderBy(m => m.CreatedAt).ThenBy(m => m.Id)
                .Skip(CoreRoutes.Offset(offset)).Take(CoreRoutes.Limit(limit)).Select(m => new { m.Id, m.Text, m.Role, m.Helpful, m.CreatedAt }).ToArrayAsync(ct);
        });
        tutor.MapPatch("/conversations/{id:guid}", async (Guid id, ConversationInput input, HttpContext http, LearningDb db, CancellationToken ct) =>
        {
            var owner = http.User.Owner();
            await using var transaction = await db.LockOwner(owner, ct);
            var conversation = await db.Conversations.SingleOrDefaultAsync(c => c.Id == id && c.OwnerId == owner, ct) ?? throw RequestProblem.Missing();
            conversation.Title = input.Title.Trim();
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return Results.Ok(new { conversation.Id, conversation.Title });
        });
        tutor.MapDelete("/conversations/{id:guid}", async (Guid id, HttpContext http, LearningDb db, CancellationToken ct) =>
        {
            var owner = http.User.Owner();
            await using var transaction = await db.LockOwner(owner, ct);
            var conversation = await db.Conversations.SingleOrDefaultAsync(c => c.Id == id && c.OwnerId == owner, ct) ?? throw RequestProblem.Missing();
            db.Conversations.Remove(conversation);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return Results.NoContent();
        });
        tutor.MapPost("/turns", async (TutorInput input, HttpContext http, LearningDb db, CurriculumService curriculum, ITutorService tutorService, CancellationToken ct) =>
        {
            var owner = await RequireTutorTurnOwnership(input, http, db, curriculum, ct);
            return await tutorService.ReplyAsync(owner, input.ConversationId, input.Message, input.ConceptId, input.DocumentId, ct);
        });
        tutor.MapPost("/turns/stream", async (TutorInput input, HttpContext http, LearningDb db, CurriculumService curriculum, ITutorService tutorService, CancellationToken ct) =>
        {
            var owner = await RequireTutorTurnOwnership(input, http, db, curriculum, ct);
            http.Response.Headers.ContentType = "text/event-stream";
            http.Response.Headers.CacheControl = "no-cache";
            http.Response.Headers["X-Accel-Buffering"] = "no";
            try
            {
                // Provider completion precedes persistence and optional document verification.
                // Send a single terminal event only once the entire turn has completed.
                AiStreamChunk? final = null;
                await foreach (var chunk in tutorService.ReplyStreamAsync(owner, input.ConversationId, input.Message, input.ConceptId, input.DocumentId, ct))
                {
                    if (chunk.IsFinal)
                    {
                        final = chunk with { DeltaText = "", InputTokens = chunk.InputTokens ?? final?.InputTokens,
                            OutputTokens = chunk.OutputTokens ?? final?.OutputTokens };
                        if (chunk.DeltaText.Length == 0) continue;
                    }
                    await WriteChunk(chunk with { IsFinal = false });
                }
                if (final is not null) await WriteChunk(final);

                async Task WriteChunk(AiStreamChunk frame)
                {
                    var json = System.Text.Json.JsonSerializer.Serialize(frame, System.Text.Json.JsonSerializerOptions.Web);
                    await http.Response.WriteAsync($"data: {json}\n\n", ct);
                    await http.Response.Body.FlushAsync(ct);
                }
            }
            catch (RequestProblem problem)
            {
                await http.Response.WriteAsync($"data: {System.Text.Json.JsonSerializer.Serialize(new { error = true, title = problem.Title, detail = problem.Message })}\n\n", ct);
                await http.Response.Body.FlushAsync(ct);
            }
        });
    }

    private static async Task<Guid> RequireTutorTurnOwnership(TutorInput input, HttpContext http, LearningDb db, CurriculumService curriculum, CancellationToken ct)
    {
        var owner = http.User.Owner();
        if (!await db.Conversations.AnyAsync(c => c.Id == input.ConversationId && c.OwnerId == owner, ct) ||
            input.DocumentId.HasValue && !await db.Documents.AnyAsync(d => d.Id == input.DocumentId && d.OwnerId == owner, ct) ||
            input.ConceptId.HasValue && !await curriculum.OwnedConcepts(owner).AnyAsync(c => c.Id == input.ConceptId, ct))
            throw RequestProblem.Missing();
        return owner;
    }
}
