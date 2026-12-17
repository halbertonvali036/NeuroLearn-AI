using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NeuroLearn.Application;
using NeuroLearn.Domain;

namespace NeuroLearn.Infrastructure;

/// <summary>
/// Real tutor implementation on top of <see cref="IAiOrchestrator"/>. Replaces the old always-503
/// <c>UnavailableTutor</c>, but preserves its exact "not configured" message so nothing downstream depends on
/// wording that changed. Two separate persistence rules matter here and are load-bearing, not incidental:
/// (1) the learner's message is always saved before the AI is ever called, so a provider failure never loses
/// what the student typed; (2) the assistant's reply is saved only once the call actually succeeds, so a failure
/// never leaves a fabricated answer in the transcript.
/// </summary>
public sealed class TutorService(LearningDb db, IAiOrchestrator orchestrator, CurriculumService curriculum,
    IDocumentContextProvider documents, ILogger<TutorService> logger) : ITutorService
{
    private const int ContextCharBudget = 6000;
    private const int MaxDocumentChunks = 5;

    public async Task<TutorTurnResult> ReplyAsync(Guid ownerId, Guid conversationId, string message, Guid? conceptId, Guid? documentId, CancellationToken ct)
    {
        EnsureConfigured();
        var prompt = await BeginTurn(ownerId, conversationId, message, conceptId, documentId, "TutorTurn", ct);

        AiResponse response;
        try { response = await orchestrator.GenerateAsync(ownerId, prompt, ct); }
        catch (AiProviderException ex) { throw Translate(ex); }

        var parsed = ParseTurn(response.Json);
        var verifiedCitations = VerifiedCitations(parsed.Citations, prompt, documentId);
        var assistantMessage = await PersistMessage(conversationId, "assistant", parsed.Reply, conceptId, documentId, ct);
        return new TutorTurnResult(assistantMessage.Id, parsed.Reply, verifiedCitations, parsed.FollowUps);
    }

    public async IAsyncEnumerable<AiStreamChunk> ReplyStreamAsync(Guid ownerId, Guid conversationId, string message, Guid? conceptId, Guid? documentId,
        [EnumeratorCancellation] CancellationToken ct)
    {
        EnsureConfigured();
        var prompt = await BeginTurn(ownerId, conversationId, message, conceptId, documentId, "", ct);
        var streamPrompt = documentId is null ? prompt : prompt with
        {
            Instruction = prompt.Instruction + " Write the answer in plain Markdown without source IDs or inline citations. Sources will be linked separately."
        };

        var buffer = new StringBuilder();
        var enumerator = orchestrator.StreamAsync(ownerId, streamPrompt, ct).GetAsyncEnumerator(ct);
        try
        {
            while (true)
            {
                bool moved;
                try { moved = await enumerator.MoveNextAsync(); }
                catch (AiProviderException ex) { throw Translate(ex); }
                if (!moved) break;
                var chunk = enumerator.Current;
                buffer.Append(chunk.DeltaText);
                yield return chunk;
                if (chunk.IsFinal) break;
            }
        }
        finally { await enumerator.DisposeAsync(); }

        if (buffer.Length == 0) yield break;
        await PersistMessage(conversationId, "assistant", buffer.ToString(), conceptId, documentId, ct);

        if (documentId is null) yield break;
        IReadOnlyList<TutorCitation> citations = [];
        IReadOnlyList<string> followUps = [];
        try
        {
            // Verify the actual answer, without running concurrent operations on a scoped DbContext.
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(12));
            var verification = prompt with
            {
                SchemaName = "TutorTurn",
                Instruction = EducationalPrompts.Boundary +
                    $"Verify the supplied prior answer against document {documentId}. For each supported claim, include a short exact substring " +
                    $"of a supporting source in citations, with documentId \"{documentId}\" and chunkId copied from that source's id. " +
                    "Use an empty citations list if unsupported. Set reply to the prior answer, and followUps to [].",
                UntrustedSources = [.. prompt.UntrustedSources, EducationalPrompts.Context("Prior answer: " + buffer)]
            };
            var parsed = ParseTurn((await orchestrator.GenerateAsync(ownerId, verification, timeout.Token)).Json);
            citations = VerifiedCitations(parsed.Citations, prompt, documentId);
            followUps = parsed.FollowUps;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
        catch (RequestProblem) { }
        catch (AiProviderException ex)
        {
            // Best-effort, matching this codebase's existing per-chunk failure style (see DocumentEmbeddingWorker):
            // the visible reply already succeeded and was already persisted above - citations simply don't show
            // up for this turn, nothing here can retroactively fail an already-completed turn.
            logger.LogWarning("Streaming citation call failed ({Kind}); turn completed without citations.", ex.Kind);
        }
        // A provider can omit citations or reflow a quote across lines. Only link a complete
        // source sentence actually reproduced in the reply, never a similarity-based guess.
        if (citations.Count == 0)
        {
            var answer = FoldWhitespace(buffer.ToString().Replace("**", ""));
            foreach (var source in prompt.UntrustedSources.Where(source => source.Id != Guid.Empty))
            {
                var exact = FindQuotedSentence(source.Text, answer);
                if (exact is null) continue;
                citations = [new TutorCitation(documentId.Value.ToString(), source.Id.ToString(), exact)];
                break;
            }
        }
        if (citations.Count > 0 || followUps.Count > 0)
            yield return new AiStreamChunk("", true, null, null, citations, followUps);
    }

    private static string FoldWhitespace(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    internal static string? FindQuotedSentence(string source, string answer) =>
        Regex.Split(source, @"(?<=[.!?])\s+|\r?\n\r?\n")
            .Select(sentence => sentence.Trim())
            .FirstOrDefault(sentence => sentence.Length is >= 40 and <= 500 &&
                sentence[^1] is '.' or '!' or '?' && answer.Contains(FoldWhitespace(sentence), StringComparison.Ordinal));

    /// <summary>
    /// Code-enforced guarantee, not just a prompt instruction: a citation is only trusted if its chunkId matches
    /// a source actually sent to the model for this exact call. Anything else is a hallucinated citation and is
    /// dropped. Shared by both the non-streaming turn and the streaming turn's parallel citation call.
    /// </summary>
    private static IReadOnlyList<TutorCitation> VerifiedCitations(IReadOnlyList<TutorCitation> citations, AiPrompt prompt, Guid? documentId)
    {
        if (documentId is null) return [];
        return citations.Where(c => c.DocumentId == documentId.ToString() && !string.IsNullOrWhiteSpace(c.Quote) &&
            c.Quote.Length <= 500 && prompt.UntrustedSources.Any(s => s.Id != Guid.Empty && s.Id.ToString() == c.ChunkId &&
                s.Text.Contains(c.Quote, StringComparison.Ordinal))).Distinct().Take(MaxDocumentChunks).ToArray();
    }

    private void EnsureConfigured()
    {
        if (!orchestrator.IsConfigured)
            throw new RequestProblem(503, "AI tutor provider is not configured", "No inference was performed and the prompt was not stored.");
    }

    private async Task<TutorMessage> PersistMessage(Guid conversationId, string role, string text, Guid? conceptId, Guid? documentId, CancellationToken ct)
    {
        var entity = new TutorMessage { ConversationId = conversationId, Role = role, Text = text, ConceptId = conceptId, DocumentId = documentId };
        db.Messages.Add(entity);
        await db.SaveChangesAsync(ct);
        return entity;
    }

    private async Task<AiPrompt> BeginTurn(Guid ownerId, Guid conversationId, string message, Guid? conceptId, Guid? documentId, string schemaName, CancellationToken ct)
    {
        if (!await db.Conversations.AnyAsync(c => c.Id == conversationId && c.OwnerId == ownerId, ct)) throw RequestProblem.Missing();
        var current = await PersistMessage(conversationId, "user", message, conceptId, documentId, ct);
        var preferences = await db.Preferences.AsNoTracking().SingleOrDefaultAsync(p => p.UserId == ownerId, ct);
        var profile = await db.Profiles.Where(p => p.UserId == ownerId).Select(p => new { p.Goal, p.EducationLevel }).SingleOrDefaultAsync(ct);

        var context = new StringBuilder();
        var budget = ContextCharBudget;

        if (conceptId is { } cid)
        {
            var info = await (from c in curriculum.OwnedConcepts(ownerId)
                join t in db.Topics on c.TopicId equals t.Id
                join s in db.Subjects on t.SubjectId equals s.Id
                where c.Id == cid
                select new { c.Name, c.Summary, Topic = t.Name, Subject = s.Name }).SingleOrDefaultAsync(ct);
            if (info is not null)
            {
                var mastery = await db.Mastery.AsNoTracking().SingleOrDefaultAsync(m => m.OwnerId == ownerId && m.ConceptId == cid, ct);
                var masteryText = mastery is null
                    ? "no assessment evidence yet for this concept"
                    : $"mastery score {mastery.Score:0}/100 from {mastery.Evidence} piece(s) of evidence, last updated {mastery.UpdatedAt:yyyy-MM-dd}";

                var prereqIds = await db.Prerequisites.Where(p => p.ConceptId == cid).Select(p => p.RequiredId).ToArrayAsync(ct);
                var prereqMastery = await db.Mastery.AsNoTracking()
                    .Where(m => m.OwnerId == ownerId && prereqIds.Contains(m.ConceptId)).Select(m => m.Score).ToArrayAsync(ct);
                var prereqText = prereqIds.Length == 0 ? "none"
                    : prereqMastery.Length < prereqIds.Length ? "at least one prerequisite has no evidence yet"
                    : prereqMastery.Min() < 70 ? "at least one prerequisite is below mastery (score < 70)"
                    : "all prerequisites are at or above mastery";

                Append(context, ref budget,
                    $"Subject: {info.Subject}. Topic: {info.Topic}. Concept: {info.Name}. Summary: {info.Summary}. " +
                    $"Student's persisted evidence for this concept: {masteryText}. Prerequisite readiness: {prereqText}.\n");
            }
        }

        var sources = new List<AiSource>();
        if (documentId is { } did && budget > 0)
        {
            var chunks = await documents.GetRelevantChunksAsync(ownerId, did, message, MaxDocumentChunks, ct);
            foreach (var chunk in chunks)
            {
                if (budget <= 0) break;
                var text = chunk.Text.Length > budget ? chunk.Text[..budget] : chunk.Text;
                budget -= text.Length;
                sources.Add(new AiSource(chunk.Id, text));
            }
        }

        var history = await db.Messages.Where(m => m.ConversationId == conversationId && m.Id != current.Id && m.CreatedAt <= current.CreatedAt)
            .OrderByDescending(m => m.CreatedAt).Take(6).Select(m => new { m.Role, m.Text }).ToListAsync(ct);
        var scores = await db.Attempts.Where(a => a.OwnerId == ownerId && a.CompletedAt != null && a.Score != null)
            .OrderByDescending(a => a.CompletedAt).Take(3).Select(a => a.Score).ToListAsync(ct);
        var measured = from m in db.Mastery.Where(m => m.OwnerId == ownerId)
                       join c in curriculum.OwnedConcepts(ownerId) on m.ConceptId equals c.Id
                       select new { c.Name, m.Score };
        var weak = await measured.Where(m => m.Score < 70).OrderBy(m => m.Score).Take(3).ToListAsync(ct);
        var strong = await measured.Where(m => m.Score >= 85).OrderByDescending(m => m.Score).Take(3).ToListAsync(ct);
        if (profile != null || scores.Count + weak.Count + strong.Count > 0)
            context.AppendLine(JsonSerializer.Serialize(new { profile, preferences?.PreferredStudyMinutes, scores, weak, strong }));
        foreach (var turn in history.AsEnumerable().Reverse())
            context.AppendLine($"{turn.Role}: {turn.Text[..Math.Min(500, turn.Text.Length)]}");
        if (context.Length > 0) sources.Add(EducationalPrompts.Context(context.ToString()));
        var instruction = EducationalPrompts.Tutor(preferences?.Language ?? "en", documentId);

        return new AiPrompt(instruction, message, sources, schemaName);
    }

    private static void Append(StringBuilder context, ref int budget, string text)
    {
        if (budget <= 0) return;
        var slice = text.Length > budget ? text[..budget] : text;
        context.Append(slice);
        budget -= slice.Length;
    }

    private static ParsedTurn ParseTurn(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("reply", out var replyProp))
            {
                var reply = replyProp.GetString() ?? "";
                var citations = root.TryGetProperty("citations", out var citationsProp) && citationsProp.ValueKind == JsonValueKind.Array
                    ? citationsProp.EnumerateArray().Select(c => new TutorCitation(
                        c.TryGetProperty("documentId", out var d) ? d.GetString() ?? "" : "",
                        c.TryGetProperty("chunkId", out var k) ? k.GetString() ?? "" : "",
                        c.TryGetProperty("quote", out var q) ? q.GetString() ?? "" : "")).ToArray()
                    : [];
                var followUps = root.TryGetProperty("followUps", out var followUpsProp) && followUpsProp.ValueKind == JsonValueKind.Array
                    ? followUpsProp.EnumerateArray().Select(f => f.GetString() ?? "").Where(f => f.Length > 0).ToArray()
                    : [];
                if (!string.IsNullOrWhiteSpace(reply)) return new ParsedTurn(reply, citations, followUps.Take(3).ToArray());
            }
            if (root.TryGetProperty("text", out var textProp) && textProp.GetString() is { Length: > 0 } text)
                return new ParsedTurn(text, [], []);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { }
        throw new RequestProblem(503, "The tutor returned an invalid response. Please try again.");
    }

    private record ParsedTurn(string Reply, IReadOnlyList<TutorCitation> Citations, IReadOnlyList<string> FollowUps);

    private static RequestProblem Translate(AiProviderException ex) => ex.Kind switch
    {
        AiErrorKind.InvalidRequest => RequestProblem.Invalid("The AI tutor could not process this request."),
        _ => new RequestProblem(503, "The AI tutor is temporarily unavailable",
            "The AI provider could not complete this request right now. Your message was saved; please try again shortly."),
    };
}
