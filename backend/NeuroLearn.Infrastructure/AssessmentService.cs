using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NeuroLearn.Application;
using NeuroLearn.Domain;

namespace NeuroLearn.Infrastructure;

public sealed class AssessmentService(LearningDb db, CurriculumService curriculum, TimeProvider clock)
{
    public async Task<PublicQuestion> AddQuestion(Guid owner, Guid subjectId, QuestionInput input, CancellationToken ct)
    {
        if (!Enum.IsDefined(input.Difficulty) || input.Options is not { Length: >= 2 and <= 6 } ||
            input.CorrectOption < 0 || input.CorrectOption >= input.Options.Length)
            throw RequestProblem.Invalid("Questions need 2–6 options and a correct option within the list.");
        var labels = input.Options.Select(value => CurriculumService.Required(value, 180)).ToArray();
        if (labels.Distinct(StringComparer.OrdinalIgnoreCase).Count() != labels.Length)
            throw RequestProblem.Invalid("Question options must be different.");
        await using var transaction = await db.LockOwner(owner, ct);
        await curriculum.RequireWritable(owner, subjectId, ct);
        var concepts = await curriculum.Catalog(owner, subjectId, ct);
        if (!concepts.Any(c => c.Id == input.ConceptId)) throw RequestProblem.Missing();
        var ids = concepts.Select(c => c.Id).ToArray();
        if (await db.Questions.CountAsync(q => ids.Contains(q.ConceptId), ct) >= 400)
            throw RequestProblem.Conflict("Question bank limit reached for this subject.");
        var source = input.SourceReference;
        if (source is not null && !await db.Chunks.AsNoTracking()
                .Join(db.Sections.AsNoTracking(), c => c.SectionId, s => s.Id, (c, s) => new { c.Id, s.DocumentId })
                .Join(db.Documents.AsNoTracking(), cs => cs.DocumentId, d => d.Id, (cs, d) => new { cs.Id, cs.DocumentId, d.OwnerId })
                .AnyAsync(x => x.Id == source.ChunkId && x.DocumentId == source.DocumentId && x.OwnerId == owner, ct))
            throw RequestProblem.Invalid("Source reference does not match an accessible document chunk.");
        var question = new Question
        {
            ConceptId = input.ConceptId, Difficulty = input.Difficulty,
            Prompt = CurriculumService.Required(input.Prompt, 500), CorrectOption = input.CorrectOption,
            Explanation = CurriculumService.Required(input.Explanation, 1200),
            Options = labels.Select((option, index) => new QuestionOption { Text = option, Position = index }).ToList(),
            SourceDocumentId = source?.DocumentId, SourceChunkId = source?.ChunkId,
            SourceQuote = source is null ? null : CurriculumService.Required(source.Quote, 300)
        };
        db.Questions.Add(question);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Public(question, subjectId);
    }

    public async Task<Assessment> Create(Guid owner, AssessmentInput input, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(owner, ct);
        await curriculum.RequireSubject(owner, input.SubjectId, ct);
        ValidateModes(input.Mode, input.Difficulty);
        if (input.ConceptId.HasValue && !(await curriculum.Catalog(owner, input.SubjectId, ct)).Any(c => c.Id == input.ConceptId))
            throw RequestProblem.Missing();
        var entry = new Assessment
        {
            OwnerId = owner, SubjectId = input.SubjectId, ConceptId = input.ConceptId, Title = CurriculumService.Required(input.Title, 80),
            Mode = input.Mode, Difficulty = input.Difficulty, QuestionLimit = input.QuestionLimit
        };
        db.Assessments.Add(entry);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return entry;
    }

    public async Task<StartResult> Start(Guid owner, StartRequest input, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(owner, ct);
        var configured = input.AssessmentId is { } id ? await db.Assessments.AsNoTracking()
            .SingleOrDefaultAsync(a => a.OwnerId == owner && a.Id == id, ct) ?? throw RequestProblem.Missing() : null;
        var subjectId = configured?.SubjectId ?? input.SubjectId;
        var conceptId = configured is null ? input.ConceptId : configured.ConceptId;
        var mode = configured?.Mode ?? input.Mode;
        var difficulty = configured?.Difficulty ?? input.Difficulty;
        ValidateModes(mode, difficulty);
        await curriculum.RequireSubject(owner, subjectId, ct);
        var recent = clock.GetUtcNow().AddHours(-1);
        if (await db.Attempts.CountAsync(a => a.OwnerId == owner && a.CompletedAt == null && a.CreatedAt > recent, ct) >= 20)
            throw new RequestProblem(429, "Too many unfinished assessments");
        var catalog = await curriculum.Catalog(owner, subjectId, ct);
        if (conceptId.HasValue && !catalog.Any(c => c.Id == conceptId)) throw RequestProblem.Missing();
        var bank = await Bank(catalog, conceptId, ct);
        var question = Choose(bank, catalog, difficulty, []) ?? throw RequestProblem.Conflict("No questions are available for this selection.");
        var attempt = new Attempt
        {
            OwnerId = owner, AssessmentId = configured?.Id, SubjectId = subjectId, ConceptId = conceptId,
            Mode = mode, Difficulty = difficulty, CurrentQuestionId = question.Id,
            Total = Math.Min(bank.Length, configured?.QuestionLimit ?? (conceptId.HasValue ? 3 : 5))
        };
        db.Attempts.Add(attempt);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new(attempt.Id, Public(question, subjectId), attempt.Total);
    }

    public async Task<AnswerResult> Answer(Guid owner, Guid attemptId, AnswerRequest input, CancellationToken ct)
    {
        if (input.SubmissionId == Guid.Empty || input.QuestionId == Guid.Empty) throw RequestProblem.Invalid("Question and submission IDs are required.");
        await using var transaction = await db.LockOwner(owner, ct);
        var attempt = await db.Attempts.Include(a => a.Answers).SingleOrDefaultAsync(a => a.OwnerId == owner && a.Id == attemptId, ct)
            ?? throw RequestProblem.Missing();
        var previous = attempt.Answers.SingleOrDefault(a => a.SubmissionId == input.SubmissionId);
        if (previous is not null)
        {
            if (previous.QuestionId != input.QuestionId || previous.OptionIndex != input.OptionIndex)
                throw RequestProblem.Conflict("This submission ID was already used for another answer.");
            var next = previous.NextQuestionId is { } id ? await db.Questions.AsNoTracking().Include(q => q.Options).SingleOrDefaultAsync(q => q.Id == id, ct) : null;
            await transaction.CommitAsync(ct);
            return Response(attempt, previous, next);
        }
        if (attempt.CompletedAt.HasValue || attempt.CurrentQuestionId != input.QuestionId)
            throw RequestProblem.Conflict("Only the current unanswered question can be submitted.");
        var catalog = await curriculum.Catalog(owner, attempt.SubjectId, ct);
        var bank = await Bank(catalog, attempt.ConceptId, ct);
        var question = bank.SingleOrDefault(q => q.Id == input.QuestionId)
            ?? throw RequestProblem.Conflict("The question bank changed. Start a new attempt.");
        if (!question.Options.Any(o => o.Position == input.OptionIndex)) throw RequestProblem.Invalid("Choose a listed option.");
        var answer = new AssessmentAnswer
        {
            AttemptId = attempt.Id, QuestionId = question.Id, ConceptId = question.ConceptId,
            SubmissionId = input.SubmissionId, Sequence = attempt.Answers.Count + 1, OptionIndex = input.OptionIndex,
            Correct = question.CorrectOption == input.OptionIndex, Difficulty = question.Difficulty,
            Explanation = question.Explanation, CorrectOptionIndex = question.CorrectOption,
            SourceDocumentId = question.SourceDocumentId, SourceChunkId = question.SourceChunkId, SourceQuote = question.SourceQuote
        };
        attempt.Answers.Add(answer);
        db.Answers.Add(answer);
        var history = attempt.Answers.OrderBy(a => a.Sequence).ToArray();
        var target = LearningEngine.Adjust(attempt.Difficulty, history.Select(a => new Evidence(a.Correct, a.Difficulty)).ToArray());
        var nextQuestion = history.Length < attempt.Total ? Choose(bank, catalog, target, history) : null;
        answer.NextQuestionId = attempt.CurrentQuestionId = nextQuestion?.Id;
        if (nextQuestion is null) await Finish(attempt, ct);
        await db.CommitInbox(transaction, ct);
        return Response(attempt, answer, nextQuestion);
    }

    public async Task<AttemptDto[]> History(Guid owner, int offset, int limit, CancellationToken ct) =>
        (await db.Attempts.AsNoTracking().Include(x => x.Answers).Where(a => a.OwnerId == owner && a.CompletedAt != null)
            .OrderByDescending(a => a.CompletedAt).ThenBy(a => a.Id).Skip(offset).Take(limit).ToListAsync(ct)).Select(ToDto).ToArray();

    public async Task<AttemptDto> Result(Guid owner, Guid id, CancellationToken ct) =>
        ToDto(await db.Attempts.AsNoTracking().Include(x => x.Answers)
            .SingleOrDefaultAsync(a => a.OwnerId == owner && a.CompletedAt != null && a.Id == id, ct) ?? throw RequestProblem.Missing());

    public async Task<StartResult> Current(Guid owner, Guid id, CancellationToken ct)
    {
        var attempt = await db.Attempts.AsNoTracking().SingleOrDefaultAsync(a => a.OwnerId == owner && a.Id == id, ct)
            ?? throw RequestProblem.Missing();
        if (!attempt.CurrentQuestionId.HasValue) throw RequestProblem.Conflict("This attempt is complete.");
        var q = await db.Questions.AsNoTracking().Include(q => q.Options).SingleOrDefaultAsync(q => q.Id == attempt.CurrentQuestionId, ct)
            ?? throw RequestProblem.Conflict("The question bank changed. Start a new attempt.");
        return new(id, Public(q, attempt.SubjectId), attempt.Total);
    }

    private async Task Finish(Attempt attempt, CancellationToken ct)
    {
        var utc = clock.GetUtcNow();
        var now = utc.AddTicks(-(utc.Ticks % 10)); // PostgreSQL timestamps retain microseconds.
        var mastery = await db.Mastery.Where(m => m.OwnerId == attempt.OwnerId).ToDictionaryAsync(m => m.ConceptId, ct);
        var subject = await curriculum.RequireSubject(attempt.OwnerId, attempt.SubjectId, ct);
        foreach (var group in attempt.Answers.GroupBy(a => a.ConceptId))
        {
            if (!mastery.TryGetValue(group.Key, out var row))
            {
                row = new Mastery { OwnerId = attempt.OwnerId, ConceptId = group.Key };
                mastery[group.Key] = row;
                db.Mastery.Add(row);
            }
            var value = LearningEngine.Update(new(row.Score, row.Evidence), group.Select(a => new Evidence(a.Correct, a.Difficulty)).ToArray(), attempt.Mode);
            row.Score = value.Score;
            row.Evidence = value.Count;
            row.UpdatedAt = now;
            db.MasteryHistory.Add(new() { OwnerId = attempt.OwnerId, AttemptId = attempt.Id, ConceptId = group.Key, Score = value.Score, Evidence = value.Count, CreatedAt = now });
        }
        attempt.Score = LearningEngine.Score(attempt.Answers.Select(a => a.Correct));
        attempt.CompletedAt = now;
        // Assigned attempts have a submission stub from the first question. Notify only on final grading.
        var roomId = await (from s in db.Submissions join a in db.Assignments on s.AssignmentId equals a.Id
            where s.AttemptId == attempt.Id && s.StudentId == attempt.OwnerId && a.IsGraded
            select (Guid?)a.ClassroomId).SingleOrDefaultAsync(ct);
        if (roomId is Guid room)
        {
            await db.LockTransaction($"classroom:{room}", ct);
            var submitted = await (from s in db.Submissions join a in db.Assignments on s.AssignmentId equals a.Id
                join c in db.Classrooms on a.ClassroomId equals c.Id
                where c.Id == room && s.AttemptId == attempt.Id && s.StudentId == attempt.OwnerId &&
                    db.Memberships.Any(m => m.ClassroomId == room && m.StudentId == attempt.OwnerId && m.AcceptedAt != null)
                select new { c.OwnerId, a.Title, s.Id }).SingleOrDefaultAsync(ct);
            if (submitted != null)
            {
                db.Notify(submitted.OwnerId, "submission", submitted.Title, submitted.Id, room);
                db.Notify(attempt.OwnerId, "graded", $"{submitted.Title} · {attempt.Score}%", attempt.Id, room);
            }
        }
        attempt.MasterySnapshot = JsonSerializer.Serialize(mastery.ToDictionary(m => m.Key, m => m.Value.Score));
        db.Activity.Add(new LearningActivity { OwnerId = attempt.OwnerId, SourceId = attempt.Id, SubjectId = subject.Id,
            Title = $"{subject.Name} {attempt.Mode.ToString().ToLowerInvariant()}", Kind = "assessment", CreatedAt = now });
        if (mastery.Values.Any(m => m.Score < 70) && await db.Preferences.AnyAsync(p => p.UserId == attempt.OwnerId && p.Notifications, ct))
            db.Notifications.Add(new Notification { OwnerId = attempt.OwnerId, DeduplicationKey = $"assessment:{attempt.Id}", Kind = "recommendation",
                Title = "Your assessment results and study recommendations are ready.", CreatedAt = now });
    }

    private Task<Question[]> Bank(IEnumerable<ConceptDto> catalog, Guid? target, CancellationToken ct)
    {
        var ids = catalog.Where(c => !target.HasValue || c.Id == target).Select(c => c.Id).ToArray();
        return db.Questions.AsNoTracking().Include(q => q.Options).Where(q => ids.Contains(q.ConceptId)).OrderBy(q => q.Id).Take(400).ToArrayAsync(ct);
    }

    private static Question? Choose(Question[] bank, ConceptDto[] catalog, Difficulty difficulty, IReadOnlyList<AssessmentAnswer> answers) =>
        LearningEngine.Next(bank, difficulty, answers, catalog.ToDictionary(c => c.Id, c => c.Prerequisites),
            catalog.ToDictionary(c => c.Id, c => new MasteryValue(c.Mastery ?? 0, c.EvidenceCount)));

    private static PublicQuestion Public(Question q, Guid subjectId) =>
        new(q.Id, q.ConceptId, subjectId, q.Difficulty, q.Prompt, q.Options.OrderBy(o => o.Position).Select(o => o.Text).ToArray());

    private static AnswerResult Response(Attempt attempt, AssessmentAnswer answer, Question? next) =>
        new(answer.Correct, answer.CorrectOptionIndex, answer.Explanation,
            answer.SourceDocumentId is { } docId && answer.SourceChunkId is { } chunkId
                ? new QuestionSourceReference(docId, chunkId, answer.SourceQuote ?? "")
                : null,
            next is null ? null : Public(next, attempt.SubjectId),
            answer.NextQuestionId is null && attempt.CompletedAt.HasValue ? ToDto(attempt) : null);

    private static AttemptDto ToDto(Attempt attempt)
    {
        var answers = attempt.Answers.OrderBy(a => a.Sequence).ToArray();
        var mastery = JsonSerializer.Deserialize<Dictionary<Guid, double>>(attempt.MasterySnapshot) ?? [];
        return new(attempt.Id, attempt.SubjectId, attempt.Mode, answers.Select(a => new AnswerDto(a.QuestionId, a.ConceptId, a.Correct)).ToArray(),
            attempt.Score!.Value, mastery, attempt.CompletedAt!.Value, answers.GroupBy(a => a.ConceptId).Select(g =>
                new ConceptPerformanceDto(g.Key, g.Count(a => a.Correct), g.Count(), LearningEngine.Score(g.Select(a => a.Correct)),
                    mastery.TryGetValue(g.Key, out var score) ? score : null)).ToArray());
    }

    private static void ValidateModes(AssessmentMode mode, Difficulty difficulty)
    {
        if (!Enum.IsDefined(mode) || !Enum.IsDefined(difficulty)) throw RequestProblem.Invalid("Unknown assessment mode or difficulty.");
    }
}
