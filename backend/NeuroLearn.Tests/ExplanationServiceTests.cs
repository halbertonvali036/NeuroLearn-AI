using Microsoft.EntityFrameworkCore;
using NeuroLearn.Application;
using NeuroLearn.Domain;
using NeuroLearn.Infrastructure;
using Npgsql;
using Xunit;

namespace NeuroLearn.Tests;

/// <summary>
/// Exercises <see cref="KnowledgeGapExplanationService"/> and <see cref="StudyPlanExplanationService"/> directly
/// against a real Postgres-backed <see cref="LearningDb"/> with a deterministic fake <see cref="IAiOrchestrator"/>
/// - never a real provider call. Both services are pure narrators over already-deterministic data; what's under
/// test is that they never call the AI when there's nothing to explain, that the prompt actually carries the real
/// seeded numbers (so a reviewer can trust nothing is invented), and that a malformed AI response degrades safely.
/// </summary>
public sealed class ExplanationServiceTests
{
    private sealed class FakeOrchestrator : IAiOrchestrator
    {
        public bool IsConfigured { get; set; } = true;
        public Func<AiPrompt, AiResponse>? OnGenerate;
        public bool Called { get; private set; }

        public Task<AiResponse> GenerateAsync(Guid ownerId, AiPrompt prompt, CancellationToken ct)
        {
            Called = true;
            return Task.FromResult(OnGenerate?.Invoke(prompt) ?? new AiResponse("""{"explanation":"ok"}""", 10, 5));
        }

        public IAsyncEnumerable<AiStreamChunk> StreamAsync(Guid ownerId, AiPrompt prompt, CancellationToken ct) => throw new NotSupportedException();
        public Task<float[]> EmbedAsync(Guid ownerId, string text, CancellationToken ct) => throw new NotSupportedException();
    }

    private static async Task<LearningDb> NewDb()
    {
        var connection = Environment.GetEnvironmentVariable("NEUROLEARN_TEST_POSTGRES")!;
        if (!(new NpgsqlConnectionStringBuilder(connection).Database?.EndsWith("_test", StringComparison.Ordinal) ?? false))
            throw new InvalidOperationException("Refusing integration writes to a database not ending in _test.");
        var db = new LearningDb(new DbContextOptionsBuilder<LearningDb>().UseNpgsql(connection).Options);
        await db.PrepareAsync();
        return db;
    }

    private static async Task<(Guid Owner, Guid SubjectId, Guid ConceptId)> SeedConcept(LearningDb db, double? masteryScore, int evidence = 2)
    {
        var owner = Guid.NewGuid();
        db.Users.Add(new User
        {
            Id = owner, UserName = $"exp-test-{owner:N}", NormalizedUserName = $"EXP-TEST-{owner:N}".ToUpperInvariant(),
            Email = $"{owner:N}@test.local", NormalizedEmail = $"{owner:N}@TEST.LOCAL".ToUpperInvariant(),
        });
        var subject = new Subject { OwnerId = owner, Name = $"Subject-{owner:N}" };
        db.Subjects.Add(subject);
        var topic = new Topic { SubjectId = subject.Id, Name = "Topic" };
        db.Topics.Add(topic);
        var concept = new Concept { TopicId = topic.Id, Name = $"Thermodynamics-{owner:N}", Summary = "A test concept." };
        db.Concepts.Add(concept);
        if (masteryScore is { } score)
            db.Mastery.Add(new Mastery { OwnerId = owner, ConceptId = concept.Id, Score = score, Evidence = evidence, UpdatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        return (owner, subject.Id, concept.Id);
    }

    // --- Knowledge gap explanations ---

    [PostgresFact]
    public async Task UnconfiguredOrchestratorThrowsWithoutAttemptingACall()
    {
        await using var db = await NewDb();
        var (owner, subjectId, _) = await SeedConcept(db, masteryScore: 40);
        var orchestrator = new FakeOrchestrator { IsConfigured = false };
        var service = new KnowledgeGapExplanationService(db, orchestrator, new CurriculumService(db, TimeProvider.System));

        await Assert.ThrowsAsync<AiProviderException>(() => service.ExplainAsync(owner, subjectId, CancellationToken.None));
        Assert.False(orchestrator.Called);
    }

    [PostgresFact]
    public async Task SubjectWithNoWeakOrUnassessedConceptsSkipsTheAiCallEntirely()
    {
        await using var db = await NewDb();
        var (owner, subjectId, _) = await SeedConcept(db, masteryScore: 95);
        var orchestrator = new FakeOrchestrator();
        var service = new KnowledgeGapExplanationService(db, orchestrator, new CurriculumService(db, TimeProvider.System));

        var explanation = await service.ExplainAsync(owner, subjectId, CancellationToken.None);

        Assert.False(orchestrator.Called);
        Assert.Contains("No concepts are currently flagged", explanation);
    }

    [PostgresFact]
    public async Task PromptCarriesTheActualSeededMasteryDataNotInventedNumbers()
    {
        await using var db = await NewDb();
        var (owner, subjectId, conceptId) = await SeedConcept(db, masteryScore: 37, evidence: 4);
        AiPrompt? seen = null;
        var orchestrator = new FakeOrchestrator { OnGenerate = p => { seen = p; return new AiResponse("""{"explanation":"ok"}""", 10, 5); } };
        var service = new KnowledgeGapExplanationService(db, orchestrator, new CurriculumService(db, TimeProvider.System));

        await service.ExplainAsync(owner, subjectId, CancellationToken.None);

        Assert.NotNull(seen);
        var evidence = Assert.Single(seen!.UntrustedSources).Text;
        Assert.Contains("37", evidence);
        Assert.Contains("4 piece(s) of evidence", evidence);
        Assert.Contains($"Thermodynamics-{owner:N}", evidence);
        Assert.DoesNotContain($"Thermodynamics-{owner:N}", seen.Instruction);
    }

    [PostgresFact]
    public async Task MalformedAiJsonDegradesToAFixedFallbackInsteadOfThrowing()
    {
        await using var db = await NewDb();
        var (owner, subjectId, _) = await SeedConcept(db, masteryScore: 10);
        var orchestrator = new FakeOrchestrator { OnGenerate = _ => new AiResponse("not valid json", null, null) };
        var service = new KnowledgeGapExplanationService(db, orchestrator, new CurriculumService(db, TimeProvider.System));

        var explanation = await service.ExplainAsync(owner, subjectId, CancellationToken.None);

        Assert.False(string.IsNullOrWhiteSpace(explanation));
    }

    [PostgresFact]
    public async Task CrossUserSubjectAccessIsRejected()
    {
        await using var db = await NewDb();
        var (_, subjectId, _) = await SeedConcept(db, masteryScore: 10);
        var intruder = Guid.NewGuid();
        db.Users.Add(new User
        {
            Id = intruder, UserName = $"intruder-{intruder:N}", NormalizedUserName = $"INTRUDER-{intruder:N}".ToUpperInvariant(),
            Email = $"{intruder:N}@test.local", NormalizedEmail = $"{intruder:N}@TEST.LOCAL".ToUpperInvariant(),
        });
        await db.SaveChangesAsync();
        var service = new KnowledgeGapExplanationService(db, new FakeOrchestrator(), new CurriculumService(db, TimeProvider.System));

        await Assert.ThrowsAsync<RequestProblem>(() => service.ExplainAsync(intruder, subjectId, CancellationToken.None));
    }

    // --- Study plan explanations ---

    [PostgresFact]
    public async Task UnconfiguredOrchestratorThrowsForPlanExplanationWithoutAttemptingACall()
    {
        await using var db = await NewDb();
        var owner = Guid.NewGuid();
        var orchestrator = new FakeOrchestrator { IsConfigured = false };
        var service = new StudyPlanExplanationService(db, orchestrator);
        var plan = new PlanResult([new TaskDto(Guid.NewGuid(), "Practice", DateOnly.FromDateTime(DateTime.UtcNow), 30, "High", false, null, TaskKind.Study, true, false, 600, "weak concept")], [], "UTC");

        await Assert.ThrowsAsync<AiProviderException>(() => service.ExplainAsync(owner, plan, CancellationToken.None));
        Assert.False(orchestrator.Called);
    }

    [PostgresFact]
    public async Task EmptyPlanSkipsTheAiCallEntirely()
    {
        await using var db = await NewDb();
        var orchestrator = new FakeOrchestrator();
        var service = new StudyPlanExplanationService(db, orchestrator);

        var explanation = await service.ExplainAsync(Guid.NewGuid(), new PlanResult([], [], "UTC"), CancellationToken.None);

        Assert.False(orchestrator.Called);
        Assert.False(string.IsNullOrWhiteSpace(explanation));
    }

    [PostgresFact]
    public async Task PlanPromptCarriesTheActualTaskDataAndEngineReasons()
    {
        await using var db = await NewDb();
        var owner = Guid.NewGuid();
        AiPrompt? seen = null;
        var orchestrator = new FakeOrchestrator { OnGenerate = p => { seen = p; return new AiResponse("""{"explanation":"ok"}""", 10, 5); } };
        var service = new StudyPlanExplanationService(db, orchestrator);
        var plan = new PlanResult(
            [new TaskDto(Guid.NewGuid(), "Review derivatives", new DateOnly(2026, 12, 15), 25, "High", false, null, TaskKind.Study, true, false, 540, "weak concept, exam in 3 days")],
            ["Only 15 minutes of availability remained on 2026-12-16."], "Asia/Baku");

        await service.ExplainAsync(owner, plan, CancellationToken.None);

        Assert.NotNull(seen);
        var schedule = Assert.Single(seen!.UntrustedSources).Text;
        Assert.DoesNotContain("Review derivatives", seen.Instruction);
        Assert.Contains("Review derivatives", schedule);
        Assert.Contains("weak concept, exam in 3 days", schedule);
        Assert.Contains("Only 15 minutes", schedule);
    }

    [PostgresFact]
    public async Task MalformedAiJsonDegradesToAFixedFallbackForPlanExplanationToo()
    {
        await using var db = await NewDb();
        var orchestrator = new FakeOrchestrator { OnGenerate = _ => new AiResponse("not valid json", null, null) };
        var service = new StudyPlanExplanationService(db, orchestrator);
        var plan = new PlanResult([new TaskDto(Guid.NewGuid(), "Practice", DateOnly.FromDateTime(DateTime.UtcNow), 30, "High", false, null, TaskKind.Study, true, false, 600, "weak concept")], [], "UTC");

        var explanation = await service.ExplainAsync(Guid.NewGuid(), plan, CancellationToken.None);

        Assert.False(string.IsNullOrWhiteSpace(explanation));
    }
}
