using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NeuroLearn.Application;

namespace NeuroLearn.Infrastructure;

/// <summary>
/// Explains, in natural language, a <see cref="PlanResult"/> that <see cref="PlannerService.Generate"/> already
/// produced and persisted. Takes the plan as-is (tasks, the engine's own short reasons, warnings) - there is no
/// second scheduling decision here, purely a narrative layer describing what already happened.
/// </summary>
public sealed class StudyPlanExplanationService(LearningDb db, IAiOrchestrator orchestrator) : IStudyPlanExplanationService
{
    public async Task<string> ExplainAsync(Guid ownerId, PlanResult plan, CancellationToken ct)
    {
        if (!orchestrator.IsConfigured)
            throw new AiProviderException(AiErrorKind.ProviderUnavailable, "AI provider is not configured");
        if (plan.Tasks.Length == 0) return "No tasks were scheduled for this period.";

        var language = await db.Preferences.AsNoTracking().Where(p => p.UserId == ownerId).Select(p => p.Language).FirstOrDefaultAsync(ct) ?? "en";
        var languageName = language switch { "es" => "Spanish", "tr" => "Turkish", _ => "English" };

        var data = new StringBuilder();
        foreach (var task in plan.Tasks.OrderBy(t => t.Date).ThenBy(t => t.StartMinute))
        {
            data.Append($"- {task.Date:yyyy-MM-dd} \"{task.Title}\" ({task.Kind}, {task.Minutes} min, priority {task.Priority})");
            if (!string.IsNullOrWhiteSpace(task.Reason)) data.Append($" — engine reason: {task.Reason}");
            data.Append('\n');
        }
        if (plan.Warnings.Length > 0) data.Append("Warnings from the scheduler: ").Append(string.Join("; ", plan.Warnings)).Append('\n');

        var instruction =
            $"You are an educational progress coach. Respond in {languageName}. The SCHEDULED PLAN below was already " +
            "computed and saved by a deterministic scheduler, not something " +
            "to second-guess or change. Write a short, encouraging narrative explaining the logic of this schedule: why " +
            "these tasks, in roughly this order, across these days. Reference the engine's own stated reasons where " +
            "given. Never propose a different task, time, or duration than what is listed - you are explaining this " +
            "exact plan, not revising it. " + EducationalPrompts.Boundary;

        var goal = await db.Profiles.Where(p => p.UserId == ownerId).Select(p => p.Goal).SingleOrDefaultAsync(ct);
        var prompt = new AiPrompt(instruction, "Explain this study plan.", [EducationalPrompts.Context($"Goal: {goal}\nPlan: {data}")], "LearningExplanation");
        var response = await orchestrator.GenerateAsync(ownerId, prompt, ct);
        return KnowledgeGapExplanationService.ParseExplanation(response.Json);
    }
}
