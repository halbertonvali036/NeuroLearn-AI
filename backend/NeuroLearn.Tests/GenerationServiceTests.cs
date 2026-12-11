using Microsoft.EntityFrameworkCore;
using NeuroLearn.Application;
using NeuroLearn.Domain;
using NeuroLearn.Infrastructure;
using Npgsql;
using Xunit;

namespace NeuroLearn.Tests;

/// <summary>
/// Exercises <see cref="QuizGenerationService"/> and <see cref="FlashcardGenerationService"/> directly against a
/// real Postgres-backed <see cref="LearningDb"/> with a deterministic fake <see cref="IAiOrchestrator"/> - never a
/// real provider call. These services are pure (no DB writes themselves); what's under test is prompt-shape
/// correctness, defensive parsing, and that both the quiz-generation duplicate/skip logic and the deterministic
/// <see cref="AssessmentService.AddQuestion"/> validation it runs through can never be bypassed by AI output.
/// </summary>
public sealed class GenerationServiceTests
{
    private sealed class FakeOrchestrator : IAiOrchestrator
    {
        public bool IsConfigured { get; set; } = true;
        public Func<AiPrompt, AiResponse>? OnGenerate;

        public Task<AiResponse> GenerateAsync(Guid ownerId, AiPrompt prompt, CancellationToken ct) =>
            Task.FromResult(OnGenerate?.Invoke(prompt) ?? throw new InvalidOperationException("OnGenerate not set"));

        public IAsyncEnumerable<AiStreamChunk> StreamAsync(Guid ownerId, AiPrompt prompt, CancellationToken ct) => throw new NotSupportedException();
        public Task<float[]> EmbedAsync(Guid ownerId, string text, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class EmptyDocumentContextProvider : IDocumentContextProvider
    {
        public Task<IReadOnlyList<AiSource>> GetRelevantChunksAsync(Guid ownerId, Guid documentId, string query, int maxChunks, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<AiSource>>([]);
    }

    private static async Task<LearningDb> NewDb()
    {
        var connection = Environment.GetEnvironmentVariable("NEUROLEARN_TEST_POSTGRES")!;
        if (!(new NpgsqlConnectionStringBuilder(connection).Database?.EndsWith("_test", StringComparison.Ordinal) ?? false))
            throw new InvalidOperationException("Refusing integration writes to a database not ending in _test.");
        var db = new LearningDb(new DbContextOptionsBuilder<LearningDb>().UseNpgsql(connection).Options);
        await db.Database.MigrateAsync();
        return db;
    }

    /// <summary>Seeds one owner with a subject/topic/concept (and optional mastery), returning the ids.</summary>
    private static async Task<(Guid Owner, Guid SubjectId, Guid ConceptId)> SeedConcept(LearningDb db, double? masteryScore = null)
    {
        var owner = Guid.NewGuid();
        db.Users.Add(new User
        {
            Id = owner, UserName = $"gen-test-{owner:N}", NormalizedUserName = $"GEN-TEST-{owner:N}".ToUpperInvariant(),
            Email = $"{owner:N}@test.local", NormalizedEmail = $"{owner:N}@TEST.LOCAL".ToUpperInvariant(),
        });
        var subject = new Subject { OwnerId = owner, Name = $"Subject-{owner:N}" };
        db.Subjects.Add(subject);
        var topic = new Topic { SubjectId = subject.Id, Name = "Topic" };
        db.Topics.Add(topic);
        var concept = new Concept { TopicId = topic.Id, Name = "Concept", Summary = "A test concept." };
        db.Concepts.Add(concept);
        if (masteryScore is { } score)
            db.Mastery.Add(new Mastery { OwnerId = owner, ConceptId = concept.Id, Score = score, Evidence = 3, UpdatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        return (owner, subject.Id, concept.Id);
    }

    // --- Quiz generation ---

    [PostgresFact]
    public async Task UnconfiguredOrchestratorThrowsWithoutGeneratingAnything()
    {
        await using var db = await NewDb();
        var (owner, subjectId, conceptId) = await SeedConcept(db);
        var service = new QuizGenerationService(db, new FakeOrchestrator { IsConfigured = false }, new CurriculumService(db, TimeProvider.System), new EmptyDocumentContextProvider());

        await Assert.ThrowsAsync<AiProviderException>(() =>
            service.GenerateAsync(owner, new QuizGenerationRequest(subjectId, conceptId, Difficulty.Standard, null, 3), CancellationToken.None));
    }

    [PostgresFact]
    public async Task CrossUserConceptAccessIsRejected()
    {
        await using var db = await NewDb();
        var (_, subjectId, conceptId) = await SeedConcept(db);
        var intruder = Guid.NewGuid();
        db.Users.Add(new User
        {
            Id = intruder, UserName = $"intruder-{intruder:N}", NormalizedUserName = $"INTRUDER-{intruder:N}".ToUpperInvariant(),
            Email = $"{intruder:N}@test.local", NormalizedEmail = $"{intruder:N}@TEST.LOCAL".ToUpperInvariant(),
        });
        await db.SaveChangesAsync();
        var service = new QuizGenerationService(db, new FakeOrchestrator(), new CurriculumService(db, TimeProvider.System), new EmptyDocumentContextProvider());

        await Assert.ThrowsAsync<RequestProblem>(() =>
            service.GenerateAsync(intruder, new QuizGenerationRequest(subjectId, conceptId, Difficulty.Standard, null, 3), CancellationToken.None));
    }

    [PostgresFact]
    public async Task GeneratedQuestionsPassThroughRealAddQuestionValidationUnmodified()
    {
        await using var db = await NewDb();
        var (owner, subjectId, conceptId) = await SeedConcept(db, masteryScore: 42);
        var orchestrator = new FakeOrchestrator
        {
            OnGenerate = _ => new AiResponse(
                """{"questions":[{"prompt":"What is 2+2?","options":["3","4","5"],"correctOption":1,"explanation":"Basic addition.","sourceReference":null}]}""", 30, 15),
        };
        var service = new QuizGenerationService(db, orchestrator, new CurriculumService(db, TimeProvider.System), new EmptyDocumentContextProvider());

        var generated = await service.GenerateAsync(owner, new QuizGenerationRequest(subjectId, conceptId, Difficulty.Challenge, null, 1), CancellationToken.None);

        var question = Assert.Single(generated);
        Assert.Equal(conceptId, question.ConceptId);
        Assert.Equal(Difficulty.Challenge, question.Difficulty);
        var created = await new AssessmentService(db, new CurriculumService(db, TimeProvider.System), TimeProvider.System).AddQuestion(owner, subjectId, question, CancellationToken.None);
        Assert.Equal("What is 2+2?", created.Prompt);
        Assert.DoesNotContain("correctOption", created.GetType().GetProperties().Select(p => p.Name)); // PublicQuestion never exposes the answer
    }

    [PostgresFact]
    public async Task MalformedAiJsonDegradesToNoGeneratedQuestionsInsteadOfThrowing()
    {
        await using var db = await NewDb();
        var (owner, subjectId, conceptId) = await SeedConcept(db);
        var orchestrator = new FakeOrchestrator { OnGenerate = _ => new AiResponse("not valid json at all", null, null) };
        var service = new QuizGenerationService(db, orchestrator, new CurriculumService(db, TimeProvider.System), new EmptyDocumentContextProvider());

        var generated = await service.GenerateAsync(owner, new QuizGenerationRequest(subjectId, conceptId, Difficulty.Intro, null, 5), CancellationToken.None);

        Assert.Empty(generated);
    }

    [PostgresFact]
    public async Task OutOfRangeCorrectOptionIsRejectedByAddQuestionNotSilentlyAccepted()
    {
        await using var db = await NewDb();
        var (owner, subjectId, conceptId) = await SeedConcept(db);
        var orchestrator = new FakeOrchestrator
        {
            OnGenerate = _ => new AiResponse(
                """{"questions":[{"prompt":"Bad question","options":["a","b"],"correctOption":9,"explanation":"n/a","sourceReference":null}]}""", 10, 5),
        };
        var service = new QuizGenerationService(db, orchestrator, new CurriculumService(db, TimeProvider.System), new EmptyDocumentContextProvider());
        var generated = await service.GenerateAsync(owner, new QuizGenerationRequest(subjectId, conceptId, Difficulty.Standard, null, 1), CancellationToken.None);
        var question = Assert.Single(generated);

        await Assert.ThrowsAsync<RequestProblem>(() =>
            new AssessmentService(db, new CurriculumService(db, TimeProvider.System), TimeProvider.System).AddQuestion(owner, subjectId, question, CancellationToken.None));
    }

    [PostgresFact]
    public async Task CountIsClampedToTheOneToTwentyRange()
    {
        await using var db = await NewDb();
        var (owner, subjectId, conceptId) = await SeedConcept(db);
        AiPrompt? seen = null;
        var orchestrator = new FakeOrchestrator { OnGenerate = p => { seen = p; return new AiResponse("""{"questions":[]}""", 1, 1); } };
        var service = new QuizGenerationService(db, orchestrator, new CurriculumService(db, TimeProvider.System), new EmptyDocumentContextProvider());

        await service.GenerateAsync(owner, new QuizGenerationRequest(subjectId, conceptId, Difficulty.Standard, null, 500), CancellationToken.None);

        Assert.Contains("exactly 20", seen!.Instruction);
    }

    // --- Flashcard generation ---

    [PostgresFact]
    public async Task FlashcardGenerationRequiresAConceptOrADocument()
    {
        await using var db = await NewDb();
        var service = new FlashcardGenerationService(db, new FakeOrchestrator(), new CurriculumService(db, TimeProvider.System), new EmptyDocumentContextProvider());

        await Assert.ThrowsAsync<RequestProblem>(() =>
            service.GenerateAsync(Guid.NewGuid(), new FlashcardGenerationRequest(null, null, 3), CancellationToken.None));
    }

    [PostgresFact]
    public async Task FlashcardGenerationReturnsAPreviewAndNeverWritesToCards()
    {
        await using var db = await NewDb();
        var (owner, _, conceptId) = await SeedConcept(db);
        var orchestrator = new FakeOrchestrator
        {
            OnGenerate = _ => new AiResponse(
                """{"cards":[{"front":"Define X","back":"X is...","sourceReference":null}]}""", 10, 5),
        };
        var service = new FlashcardGenerationService(db, orchestrator, new CurriculumService(db, TimeProvider.System), new EmptyDocumentContextProvider());
        // neurolearn_test is shared and persistent across this whole session's runs, so assert a delta against a
        // baseline rather than an absolute global count (other tests' cards legitimately exist in this table).
        var cardsBefore = await db.Cards.CountAsync();

        var generated = await service.GenerateAsync(owner, new FlashcardGenerationRequest(conceptId, null, 1), CancellationToken.None);

        var card = Assert.Single(generated);
        Assert.Equal("Define X", card.Front);
        Assert.Equal(conceptId, card.ConceptId);
        Assert.Equal(cardsBefore, await db.Cards.CountAsync()); // preview only - confirm step is a separate call
    }

    [PostgresFact]
    public async Task ConfirmEndpointPathPersistsExactlyTheSubmittedCardsWithConceptAndSourceReference()
    {
        await using var db = await NewDb();
        var (owner, _, conceptId) = await SeedConcept(db);
        var deck = new Deck { OwnerId = owner, Name = "Deck" };
        db.Decks.Add(deck);
        await db.SaveChangesAsync();
        var curriculum = new CurriculumService(db, TimeProvider.System);
        var productivity = new Productivity(db, new PlannerService(db, curriculum, TimeProvider.System), curriculum, TimeProvider.System);

        var saved = await productivity.SaveCard(owner, deck.Id, null, new CardInput("Front text", "Back text", conceptId, "p.3"), CancellationToken.None);

        Assert.Equal("Front text", saved.Front);
        Assert.Equal(conceptId, saved.ConceptId);
        Assert.Equal("p.3", saved.SourceReference);
        var intruder = Guid.NewGuid();
        await Assert.ThrowsAsync<RequestProblem>(() => productivity.SaveCard(intruder, deck.Id, null, new CardInput("x", "y", null, null), CancellationToken.None));
    }
}
