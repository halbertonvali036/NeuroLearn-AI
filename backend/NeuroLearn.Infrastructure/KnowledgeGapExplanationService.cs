using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NeuroLearn.Application;

namespace NeuroLearn.Infrastructure;

/// <summary>
/// Explains, in natural language, the knowledge gaps and recommended actions that
/// <see cref="CurriculumService.Catalog"/>/<see cref="CurriculumService.Recommendations"/> already computed
/// deterministically. This service never invents a mastery score, action, or prerequisite relationship - it only
/// narrates the numbers it's given. If a <c>subjectId</c> is supplied, it must already belong to the caller
/// (checked via <see cref="CurriculumService.RequireSubject"/>) - a mismatched id is rejected outright rather than
/// silently returning an empty explanation that could look like "nothing wrong" for someone else's subject.
/// </summary>
public sealed class KnowledgeGapExplanationService(LearningDb db, IAiOrchestrator orchestrator, CurriculumService curriculum) : IKnowledgeGapExplanationService
{
    private const string NothingFlaggedMessage = "No concepts are currently flagged for attention - everything assessed so far is at or above mastery.";

    public async Task<string> ExplainAsync(Guid ownerId, Guid? subjectId, CancellationToken ct)
    {
        if (!orchestrator.IsConfigured)
            throw new AiProviderException(AiErrorKind.ProviderUnavailable, "AI provider is not configured");
        if (subjectId is { } sid) await curriculum.RequireSubject(ownerId, sid, ct, includeArchived: true);

        var catalog = await curriculum.Catalog(ownerId, subjectId, ct);
        var flagged = catalog.Where(c => c.Mastery is null or < 70).ToArray();
        if (flagged.Length == 0) return NothingFlaggedMessage;

        var language = await db.Preferences.AsNoTracking().Where(p => p.UserId == ownerId).Select(p => p.Language).FirstOrDefaultAsync(ct) ?? "en";
        var languageName = language switch { "az" => "Azerbaijani", "tr" => "Turkish", _ => "English" };

        var data = new StringBuilder();
        foreach (var c in flagged)
        {
            var masteryText = c.Mastery is { } score ? $"mastery {score:0}/100 ({c.EvidenceCount} piece(s) of evidence)" : "no assessment evidence yet";
            data.Append($"- Concept \"{c.Name}\" (topic \"{c.Topic}\"): {masteryText}; prerequisites met: {c.PrerequisitesMet}; recommended action: {c.RecommendedAction}.\n");
        }

        var instruction =
            $"You are an educational progress coach. Respond in {languageName}. The LEARNER DATA below is server-computed " +
            "and completely trustworthy - it is not student-supplied, so no untrusted-content caution is needed for it. " +
            "Explain in plain, encouraging language which concepts need practice and why, which prerequisites to review " +
            "first if any are blocking, what to study next, how the student can improve, and when reassessment would be " +
            "useful. Never state a mastery score, action, or prerequisite relationship that is not present in the data " +
            "below - you are explaining these exact numbers, not inventing new ones. Keep it concise (a short paragraph " +
            "or a few bullet points).\n\nLEARNER DATA:\n" + data;

        var prompt = new AiPrompt(instruction, "Explain my current knowledge gaps and what to do about them.", [], "LearningExplanation");
        var response = await orchestrator.GenerateAsync(ownerId, prompt, ct);
        return ParseExplanation(response.Json);
    }

    internal static string ParseExplanation(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("explanation", out var e) && e.ValueKind == JsonValueKind.String && e.GetString() is { Length: > 0 } text)
                return text;
            if (doc.RootElement.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String && t.GetString() is { Length: > 0 } fallbackText)
                return fallbackText;
        }
        catch (JsonException) { /* fall through to the fixed fallback below */ }
        return "An explanation could not be generated right now, but your mastery scores and recommended actions above are accurate and server-computed.";
    }
}
