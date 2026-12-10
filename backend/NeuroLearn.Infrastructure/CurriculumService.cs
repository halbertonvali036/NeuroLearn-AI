using Microsoft.EntityFrameworkCore;
using NeuroLearn.Application;
using NeuroLearn.Domain;

namespace NeuroLearn.Infrastructure;

public sealed class CurriculumService(LearningDb db, TimeProvider clock) : ILearningRecommendationService
{
    public IQueryable<Subject> OwnedSubjects(Guid owner) => db.Subjects.Where(s => s.OwnerId == owner);
    public IQueryable<Topic> OwnedTopics(Guid owner) => from topic in db.Topics
        join subject in OwnedSubjects(owner) on topic.SubjectId equals subject.Id select topic;
    public IQueryable<Concept> OwnedConcepts(Guid owner) => from concept in db.Concepts
        join topic in OwnedTopics(owner) on concept.TopicId equals topic.Id select concept;

    public async Task<Subject> RequireSubject(Guid owner, Guid id, CancellationToken ct, bool includeArchived = false) =>
        await OwnedSubjects(owner).SingleOrDefaultAsync(s => s.Id == id && (includeArchived || s.ArchivedAt == null), ct)
        ?? throw RequestProblem.Missing();

    public async Task<Subject> RequireWritable(Guid owner, Guid id, CancellationToken ct, bool includeArchived = false)
    {
        var subject = await RequireSubject(owner, id, ct, includeArchived);
        if (subject.ReadOnly) throw RequestProblem.Conflict("Assigned curriculum is read-only.");
        return subject;
    }

    public async Task<Page<SubjectDto>> List(Guid owner, int offset, int limit, bool archived, string? search, CancellationToken ct)
    {
        if (search?.Length > 60) throw RequestProblem.Invalid("Search text is too long.");
        var query = OwnedSubjects(owner).AsNoTracking().Where(s => archived || s.ArchivedAt == null);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            query = query.Where(s => s.Name.ToLower().Contains(term));
        }
        var total = await query.CountAsync(ct);
        var items = await query.OrderBy(s => s.Name).ThenBy(s => s.Id).Skip(offset).Take(limit)
            .Select(s => new SubjectDto(s.Id, s.Name, s.Description, s.Color, s.ArchivedAt != null)).ToArrayAsync(ct);
        return new(items, offset, limit, total);
    }

    public async Task<SubjectDto> SaveSubject(Guid owner, Guid? id, SubjectInput input, CancellationToken ct)
    {
        var name = Required(input.Name, 45);
        await using var transaction = await db.LockOwner(owner, ct);
        if (await OwnedSubjects(owner).AnyAsync(s => s.Id != id && s.Name == name, ct))
            throw RequestProblem.Conflict("A subject with that name already exists.");
        var subject = id is { } key ? await RequireWritable(owner, key, ct, true) : new Subject { OwnerId = owner };
        if (!id.HasValue)
        {
            if (await OwnedSubjects(owner).CountAsync(ct) >= 40) throw RequestProblem.Conflict("Subject limit reached.");
            db.Subjects.Add(subject);
        }
        subject.Name = name;
        subject.Description = input.Description?.Trim() ?? "";
        subject.Color = input.Color ?? "violet";
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ToDto(subject);
    }

    public async Task<SubjectDto> Archive(Guid owner, Guid id, bool archived, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(owner, ct);
        var subject = await RequireWritable(owner, id, ct, true);
        subject.ArchivedAt = archived ? clock.GetUtcNow() : null;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ToDto(subject);
    }

    public async Task DeleteSubject(Guid owner, Guid id, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(owner, ct);
        var subject = await RequireWritable(owner, id, ct, true);
        if (await db.Documents.AnyAsync(d => d.SubjectId == id, ct))
            throw RequestProblem.Conflict("Delete the subject's private documents before deleting the subject.");
        db.Subjects.Remove(subject);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<Topic> SaveTopic(Guid owner, Guid subjectId, Guid? topicId, TopicInput input, CancellationToken ct)
    {
        var name = Required(input.Name, 55);
        await using var transaction = await db.LockOwner(owner, ct);
        await RequireWritable(owner, subjectId, ct);
        if (await db.Topics.AnyAsync(t => t.SubjectId == subjectId && t.Id != topicId && t.Name == name, ct))
            throw RequestProblem.Conflict("A topic with that name already exists.");
        var topic = topicId is { } key ? await db.Topics.SingleOrDefaultAsync(t => t.Id == key && t.SubjectId == subjectId, ct)
            ?? throw RequestProblem.Missing() : new Topic { SubjectId = subjectId };
        topic.Name = name;
        if (topicId is null) db.Topics.Add(topic);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return topic;
    }

    public async Task<ConceptDto> SaveConcept(Guid owner, Guid subjectId, Guid? id, ConceptInput input, CancellationToken ct)
    {
        var name = Required(input.Name, 55);
        var topicName = Required(input.Topic, 55);
        var summary = Required(input.Summary, 1200);
        await using var transaction = await db.LockOwner(owner, ct);
        await RequireWritable(owner, subjectId, ct);
        var catalog = await Catalog(owner, subjectId, ct);
        var conceptId = id ?? Guid.NewGuid();
        if (id.HasValue && !catalog.Any(c => c.Id == id)) throw RequestProblem.Missing();
        if (!id.HasValue && catalog.Length >= 150) throw RequestProblem.Conflict("Concept limit reached for this subject.");
        var parents = (input.Prerequisites ?? []).Distinct().Order().ToArray();
        if (parents.Any(parent => parent == conceptId || !catalog.Any(c => c.Id == parent)))
            throw RequestProblem.Invalid("Prerequisites must be different concepts in this subject.");
        var graph = catalog.ToDictionary(c => c.Id, c => c.Prerequisites);
        graph[conceptId] = parents;
        try { LearningEngine.Path([conceptId], graph); }
        catch (ArgumentException) { throw RequestProblem.Invalid("Prerequisites would form a cycle."); }
        var topic = await db.Topics.SingleOrDefaultAsync(t => t.SubjectId == subjectId && t.Name == topicName, ct);
        if (topic is null)
        {
            topic = new() { Name = topicName, SubjectId = subjectId };
            db.Topics.Add(topic);
        }
        if (await db.Concepts.AnyAsync(c => c.Id != id && c.TopicId == topic.Id && c.Name == name, ct))
            throw RequestProblem.Conflict("A concept with this name already exists in the topic.");
        var concept = id.HasValue ? await db.Concepts.SingleAsync(c => c.Id == conceptId, ct) : new Concept { Id = conceptId };
        concept.TopicId = topic.Id;
        concept.Name = name;
        concept.Summary = summary;
        if (!id.HasValue) db.Concepts.Add(concept);
        var edges = await db.Prerequisites.Where(p => p.ConceptId == conceptId).ToArrayAsync(ct);
        db.Prerequisites.RemoveRange(edges.Where(p => !parents.Contains(p.RequiredId)));
        db.Prerequisites.AddRange(parents.Where(p => !edges.Any(e => e.RequiredId == p)).Select(p => new Prerequisite { ConceptId = conceptId, RequiredId = p }));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return (await Catalog(owner, subjectId, ct)).Single(c => c.Id == conceptId);
    }

    public async Task DeleteConcept(Guid owner, Guid subjectId, Guid id, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(owner, ct);
        await RequireWritable(owner, subjectId, ct);
        var concept = await (from c in OwnedConcepts(owner) join t in db.Topics on c.TopicId equals t.Id
            where t.SubjectId == subjectId && c.Id == id select c).SingleOrDefaultAsync(ct) ?? throw RequestProblem.Missing();
        db.Concepts.Remove(concept);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<ConceptDto[]> Catalog(Guid owner, Guid? subjectId, CancellationToken ct)
    {
        var rows = await (from s in OwnedSubjects(owner).AsNoTracking()
            join t in db.Topics on s.Id equals t.SubjectId
            join c in db.Concepts on t.Id equals c.TopicId
            where s.ArchivedAt == null && (!subjectId.HasValue || s.Id == subjectId)
            orderby t.Name, c.Name, c.Id
            select new { c.Id, t.SubjectId, Topic = t.Name, c.Name, c.Summary }).ToListAsync(ct);
        var ids = rows.Select(c => c.Id).ToArray();
        var graph = (await db.Prerequisites.AsNoTracking().Where(p => ids.Contains(p.ConceptId)).ToListAsync(ct))
            .GroupBy(p => p.ConceptId).ToDictionary(g => g.Key, g => g.Select(p => p.RequiredId).Order().ToArray());
        var evidence = await db.Mastery.AsNoTracking().Where(m => m.OwnerId == owner && ids.Contains(m.ConceptId))
            .ToDictionaryAsync(m => m.ConceptId, m => new MasteryValue(m.Score, m.Evidence), ct);
        return rows.Select(c =>
        {
            var value = evidence.GetValueOrDefault(c.Id, new(0, 0));
            var blocked = LearningEngine.IsBlocked(c.Id, graph, evidence);
            var action = value.Count == 0 ? "diagnose" : value.Score < 70 ? blocked ? "reviewPrerequisites" : "practice" : "reassess";
            return new ConceptDto(c.Id, c.SubjectId, c.Topic, c.Name, c.Summary, graph.GetValueOrDefault(c.Id, []),
                value.Count > 0 ? value.Score : null, value.State, value.Count, value.Confidence, !blocked, action);
        }).ToArray();
    }

    public async Task<IReadOnlyList<LearningRecommendation>> GetAsync(Guid owner, Guid? subjectId, CancellationToken ct) =>
        Recommendations(await Catalog(owner, subjectId, ct));

    public static LearningRecommendation[] Recommendations(IReadOnlyList<ConceptDto> concepts)
    {
        var map = concepts.ToDictionary(c => c.Id);
        var wanted = concepts.Where(c => c.Mastery is null or < 70).OrderBy(c => c.Mastery ?? 55).ThenBy(c => c.Id);
        var path = LearningEngine.Path(wanted.Select(c => c.Id), concepts.ToDictionary(c => c.Id, c => c.Prerequisites));
        return path.Select(id => map[id]).Where(c => c.Mastery is null or < 70).Select(c => new LearningRecommendation(
            c.Id, c.SubjectId, c.Name, c.RecommendedAction,
            c.Mastery is null ? "No assessment evidence yet." : c.PrerequisitesMet ? "Recent assessment evidence suggests targeted practice." : "Review prerequisite concepts first.", c.Mastery)).ToArray();
    }

    public static SubjectDto ToDto(Subject s) => new(s.Id, s.Name, s.Description, s.Color, s.ArchivedAt.HasValue);

    internal static string Required(string? value, int max)
    {
        var trimmed = value?.Trim() ?? "";
        return trimmed.Length is > 0 && trimmed.Length <= max ? trimmed : throw RequestProblem.Invalid($"Enter text of 1–{max} characters.");
    }
}
