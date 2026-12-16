using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NeuroLearn.Application;
using NeuroLearn.Domain;

namespace NeuroLearn.Infrastructure;

public sealed record PlanTierDto(string Key, string Name, string PriceLabel, string BillingNote, int DailyAiRequests,
    IReadOnlyList<string> Features, bool Current, bool PurchaseAvailable, string? AvailabilityNote);

public sealed record PlanOverviewDto(string CurrentPlan, string CurrentPlanName, int DailyAiUsed, int DailyAiLimit,
    bool PaymentsEnabled, bool ProAvailable, string Notice, IReadOnlyList<PlanTierDto> Tiers);

/// <summary>
/// Free/Pro entitlement presentation and enforcement. No payment processor is integrated and no endpoint activates
/// Pro by purchase: Pro is an illustrative tier that an administrator may assign for now. Actual AI usage caps are
/// enforced server-side in <see cref="AiOrchestrator"/> using the same PlatformSettings keys read here.
/// </summary>
public sealed class PlanService(LearningDb db, TimeProvider clock, IOptions<AiProviderOptions> aiOptions)
{
    public static readonly string[] FreeFeatures =
    [
        "Adaptive assessments and knowledge map",
        "AI tutor, quiz and flashcard generation with a daily request cap",
        "Document uploads with text extraction and search",
        "Study planner, focus sessions and progress analytics",
        "Accessibility preferences and English, Spanish and Turkish",
    ];

    public static readonly string[] ProFeatures =
    [
        "Everything in Free",
        "Higher daily AI request cap for intensive study",
        "Priority AI provider capacity as it becomes available",
        "Advanced study insights and expanded exports (planned)",
        "No payment is collected — Pro is a preview tier",
    ];

    public static (int Free, int Pro) ParseLimits(IReadOnlyDictionary<string, string> settings)
    {
        var free = Parse(settings.GetValueOrDefault(AiOrchestrator.FreePlanDailyLimitKey), AiOrchestrator.FreePlanDefaultDailyLimit);
        var pro = Parse(settings.GetValueOrDefault(AiOrchestrator.ProPlanDailyLimitKey), AiOrchestrator.ProPlanDefaultDailyLimit);
        return (free, pro);
        static int Parse(string? value, int fallback) => int.TryParse(value, out var parsed) && parsed is >= 0 and <= 10_000 ? parsed : fallback;
    }

    public async Task<PlanOverviewDto> GetAsync(Guid owner, CancellationToken ct)
    {
        var plan = await db.Profiles.AsNoTracking().Where(p => p.UserId == owner).Select(p => (PlanTier?)p.Plan).SingleOrDefaultAsync(ct) ?? PlanTier.Free;
        var now = clock.GetUtcNow();
        var since = new DateTimeOffset(now.Year, now.Month, now.Day, 0, 0, 0, TimeSpan.Zero);
        var used = await db.AiRequests.CountAsync(r => r.OwnerId == owner && r.CreatedAt >= since, ct);
        var settings = await db.PlatformSettings.AsNoTracking()
            .Where(s => s.Key == AiOrchestrator.FreePlanDailyLimitKey || s.Key == AiOrchestrator.ProPlanDailyLimitKey)
            .ToDictionaryAsync(s => s.Key, s => s.Value, ct);
        var (free, pro) = ParseLimits(settings);
        var global = aiOptions.Value.DailyRequestLimitPerUser;
        int Effective(int planLimit)
        {
            var limits = new[] { planLimit, global }.Where(value => value > 0).ToArray();
            return limits.Length == 0 ? 0 : limits.Min();
        }
        var freeEffective = Effective(free);
        var proEffective = Effective(pro);
        var currentLimit = plan == PlanTier.Pro ? proEffective : freeEffective;
        return new PlanOverviewDto(plan == PlanTier.Pro ? "pro" : "free", plan == PlanTier.Pro ? "Pro" : "Free", used, currentLimit,
            PaymentsEnabled: false, ProAvailable: false,
            Notice: "No payments are processed. Pro is shown as a preview tier and can only be assigned by an administrator; Free is fully usable.",
            Tiers:
            [
                new("free", "Free", "$0", "Free forever", freeEffective, FreeFeatures, plan == PlanTier.Free, true, null),
                new("pro", "Pro", "$4.99", "per month (illustrative)", proEffective, ProFeatures, plan == PlanTier.Pro, false,
                    "Payments are not enabled yet. No upgrade can be purchased."),
            ]);
    }

    public async Task<PlanTier> SetPlanAsync(AdminRequestContext actor, Guid targetId, PlanTier plan, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw new RequestProblem(403, "Only a SuperAdmin can change a plan tier");
        if (!Enum.IsDefined(plan)) throw RequestProblem.Invalid("Unknown plan.");
        await using var transaction = await db.LockOwner(targetId, ct);
        if (!await db.Users.AnyAsync(u => u.Id == targetId, ct)) throw RequestProblem.Missing();
        var profile = await db.Profiles.SingleOrDefaultAsync(p => p.UserId == targetId, ct) ?? throw RequestProblem.Missing();
        if (profile.Plan == plan) { await transaction.CommitAsync(ct); return plan; }
        var previous = profile.Plan;
        profile.Plan = plan;
        var actorEmail = await db.Users.AsNoTracking().Where(u => u.Id == actor.Id).Select(u => u.Email ?? "").SingleOrDefaultAsync(ct);
        db.AdminAudit.Add(new AdminAuditLog
        {
            ActorId = actor.Id, ActorEmail = actorEmail ?? "", Action = "user.planChanged", TargetType = "user", TargetId = targetId.ToString(),
            Details = JsonSerializer.Serialize(new { Before = previous.ToString(), After = plan.ToString() }),
            IpAddress = actor.IpAddress, UserAgent = actor.UserAgent is { Length: > 300 } ? actor.UserAgent[..300] : actor.UserAgent,
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return plan;
    }
}
