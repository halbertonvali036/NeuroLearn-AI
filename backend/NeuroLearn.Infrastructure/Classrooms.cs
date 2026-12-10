using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using NeuroLearn.Application;
using NeuroLearn.Domain;

namespace NeuroLearn.Infrastructure;

public record ClassroomInput([Required, StringLength(80)] string Name);
public record InviteInput(Guid StudentId);
public record AssignmentInput([Required, StringLength(80)] string Title, DateTimeOffset DueAt, Guid? AssessmentId);

public sealed class Classrooms(LearningDb db, AssessmentService assessments, TimeProvider clock)
{
    public async Task<object> Create(Guid teacher, ClassroomInput input, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(teacher, ct);
        if (await db.Classrooms.CountAsync(c => c.OwnerId == teacher, ct) >= 20)
            throw RequestProblem.Conflict("Classroom limit reached.");
        var row = new Classroom { OwnerId = teacher, Name = CurriculumService.Required(input.Name, 80) };
        db.Classrooms.Add(row);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new { row.Id, row.Name };
    }

    public async Task<object> List(Guid teacher, CancellationToken ct) => await db.Classrooms.AsNoTracking().Where(c => c.OwnerId == teacher)
        .OrderBy(c => c.Name).Take(20).Select(c => new { c.Id, c.Name }).ToArrayAsync(ct);

    public async Task Invite(Guid teacher, Guid room, Guid student, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(teacher, ct);
        await Owned(teacher, room, ct);
        if (teacher == student || !await db.Users.AnyAsync(u => u.Id == student && u.DisabledAt == null &&
            db.UserRoles.Any(link => link.UserId == u.Id && db.Roles.Any(r => r.Id == link.RoleId && r.Name == "Student")), ct))
            throw RequestProblem.Missing();
        if (!await db.Memberships.AnyAsync(m => m.ClassroomId == room && m.StudentId == student, ct))
        {
            if (await db.Memberships.CountAsync(m => m.ClassroomId == room, ct) >= 200)
                throw RequestProblem.Conflict("Classroom membership limit reached.");
            db.Memberships.Add(new() { ClassroomId = room, StudentId = student });
            db.Audit.Add(new() { OwnerId = teacher, Action = "classroom.invitationCreated" });
            await db.SaveChangesAsync(ct);
        }
        await transaction.CommitAsync(ct);
    }

    public async Task<object> Memberships(Guid student, CancellationToken ct) => await (
        from member in db.Memberships.AsNoTracking() join room in db.Classrooms on member.ClassroomId equals room.Id
        where member.StudentId == student orderby room.Name select new { room.Id, room.Name, member.AcceptedAt }
    ).Take(100).ToArrayAsync(ct);

    public async Task Accept(Guid student, Guid room, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(student, ct);
        var member = await db.Memberships.SingleOrDefaultAsync(m => m.ClassroomId == room && m.StudentId == student, ct)
            ?? throw RequestProblem.Missing();
        member.AcceptedAt ??= clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task Leave(Guid student, Guid room, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(student, ct);
        var removed = await db.Memberships.Where(m => m.ClassroomId == room && m.StudentId == student).ExecuteDeleteAsync(ct);
        if (removed == 0) throw RequestProblem.Missing();
        await db.Submissions.Where(s => s.StudentId == student && db.Assignments.Any(a => a.Id == s.AssignmentId && a.ClassroomId == room)).ExecuteDeleteAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<object> CreateAssignment(Guid teacher, Guid room, AssignmentInput input, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (input.DueAt <= now || input.DueAt > now.AddYears(1)) throw RequestProblem.Invalid("Set a deadline within the next year.");
        await using var transaction = await db.LockOwner(teacher, ct);
        await Owned(teacher, room, ct);
        if (input.AssessmentId is { } id && !await db.Assessments.AnyAsync(a => a.Id == id && a.OwnerId == teacher, ct))
            throw RequestProblem.Missing();
        if (await db.Assignments.CountAsync(a => a.ClassroomId == room, ct) >= 100)
            throw RequestProblem.Conflict("Classroom assignment limit reached.");
        var row = new Assignment { ClassroomId = room, AssessmentId = input.AssessmentId, IsGraded = input.AssessmentId.HasValue,
            Title = CurriculumService.Required(input.Title, 80), DueAt = input.DueAt.ToUniversalTime() };
        db.Assignments.Add(row);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new { row.Id, row.Title, row.DueAt, row.AssessmentId };
    }

    public async Task<object> Assignments(Guid member, Guid room, CancellationToken ct)
    {
        if (!await db.Classrooms.AnyAsync(c => c.Id == room && (c.OwnerId == member ||
            db.Memberships.Any(m => m.ClassroomId == c.Id && m.StudentId == member && m.AcceptedAt != null)), ct))
            throw RequestProblem.Missing();
        return await db.Assignments.AsNoTracking().Where(a => a.ClassroomId == room).OrderBy(a => a.DueAt)
            .Take(100).Select(a => new { a.Id, a.Title, a.DueAt, IsAssessment = a.IsGraded }).ToArrayAsync(ct);
    }

    public async Task<StartResult> StartAssigned(Guid student, Guid room, Guid assignmentId, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(student, ct);
        var assignment = await AssignedTo(student, room, assignmentId, ct);
        if (assignment.AssessmentId is not { } sourceId) throw RequestProblem.Conflict("This assignment is not an assessment.");
        var prior = await db.Submissions.AsNoTracking().SingleOrDefaultAsync(s => s.AssignmentId == assignmentId && s.StudentId == student, ct);
        if (prior?.AttemptId is { } existing) return await assessments.Current(student, existing, ct);
        var source = await db.Assessments.AsNoTracking().SingleOrDefaultAsync(a => a.Id == sourceId, ct) ?? throw RequestProblem.Missing();
        if (await db.Subjects.CountAsync(s => s.OwnerId == student, ct) >= 40) throw RequestProblem.Conflict("Subject limit reached.");
        var sourceConcepts = await (
            from c in db.Concepts.AsNoTracking() join topic in db.Topics on c.TopicId equals topic.Id
            where topic.SubjectId == source.SubjectId && (source.ConceptId == null || source.ConceptId == c.Id)
            select new { c.Id, c.Name, c.Summary, Topic = topic.Name }
        ).ToListAsync(ct);
        if (sourceConcepts.Count == 0) throw RequestProblem.Conflict("No concepts are available for this assignment.");
        var keys = sourceConcepts.Select(c => c.Id).ToArray();
        var originals = await db.Questions.AsNoTracking().Include(q => q.Options).Where(q => keys.Contains(q.ConceptId)).Take(400).ToListAsync(ct);
        if (originals.Count == 0) throw RequestProblem.Conflict("No questions are available for this assignment.");
        var label = $"Assignment · {assignment.Title[..Math.Min(assignment.Title.Length, 22)]} · {assignment.Id.ToString("N")[..10]}";
        if (await db.Subjects.AnyAsync(s => s.OwnerId == student && s.Name == label, ct))
            label = $"Assignment · {Guid.NewGuid():N}";
        var subject = new Subject { OwnerId = student, Name = label, Description = "Read-only classroom assessment copy.", ReadOnly = true };
        db.Subjects.Add(subject);
        var topics = sourceConcepts.Select(c => c.Topic).Distinct().ToDictionary(name => name, name => new Topic { SubjectId = subject.Id, Name = name });
        db.Topics.AddRange(topics.Values);
        var copies = sourceConcepts.ToDictionary(c => c.Id, c => new Concept { TopicId = topics[c.Topic].Id, Name = c.Name, Summary = c.Summary });
        db.Concepts.AddRange(copies.Values);
        var originalEdges = await db.Prerequisites.AsNoTracking().Where(p => keys.Contains(p.ConceptId) && keys.Contains(p.RequiredId)).ToArrayAsync(ct);
        var edges = originalEdges.Select(p => new Prerequisite { ConceptId = copies[p.ConceptId].Id, RequiredId = copies[p.RequiredId].Id }).ToArray();
        db.Prerequisites.AddRange(edges);
        var bank = originals.Select(q => new Question
        {
            ConceptId = copies[q.ConceptId].Id, Prompt = q.Prompt, Explanation = q.Explanation, CorrectOption = q.CorrectOption, Difficulty = q.Difficulty,
            Options = q.Options.Select(o => new QuestionOption { Position = o.Position, Text = o.Text }).ToList()
        }).ToArray();
        db.Questions.AddRange(bank);
        var question = LearningEngine.Next(bank, source.Difficulty, [],
            edges.GroupBy(e => e.ConceptId).ToDictionary(g => g.Key, g => g.Select(e => e.RequiredId).ToArray()), new Dictionary<Guid, MasteryValue>())!;
        var attempt = new Attempt { OwnerId = student, SubjectId = subject.Id, ConceptId = source.ConceptId is { } cid ? copies[cid].Id : null,
            Mode = source.Mode, Difficulty = source.Difficulty, Total = Math.Min(source.QuestionLimit, bank.Length), CurrentQuestionId = question.Id };
        db.Attempts.Add(attempt);
        db.Submissions.Add(new Submission { StudentId = student, AssignmentId = assignmentId, AttemptId = attempt.Id });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new(attempt.Id, new(question.Id, question.ConceptId, subject.Id, question.Difficulty, question.Prompt,
            question.Options.OrderBy(o => o.Position).Select(o => o.Text).ToArray()), attempt.Total);
    }

    public async Task Complete(Guid student, Guid room, Guid id, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(student, ct);
        var assignment = await AssignedTo(student, room, id, ct);
        if (assignment.IsGraded) throw RequestProblem.Conflict("Complete the assigned assessment to submit it.");
        if (!await db.Submissions.AnyAsync(s => s.AssignmentId == id && s.StudentId == student, ct))
            db.Submissions.Add(new() { AssignmentId = id, StudentId = student });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<object> Progress(Guid teacher, Guid room, CancellationToken ct)
    {
        await Owned(teacher, room, ct);
        var members = await (from m in db.Memberships.AsNoTracking() join p in db.Profiles on m.StudentId equals p.UserId
            where m.ClassroomId == room && m.AcceptedAt != null orderby p.Name select new { m.StudentId, p.Name }).Take(200).ToArrayAsync(ct);
        var rows = await (from s in db.Submissions.AsNoTracking() join a in db.Assignments on s.AssignmentId equals a.Id
            where a.ClassroomId == room && db.Memberships.Any(m => m.ClassroomId == room && m.StudentId == s.StudentId && m.AcceptedAt != null)
            select new { s.StudentId, s.AssignmentId, s.AttemptId,
                Score = db.Attempts.Where(at => at.Id == s.AttemptId && at.OwnerId == s.StudentId && at.CompletedAt != null).Select(at => at.Score).FirstOrDefault() }
        ).Take(20000).ToArrayAsync(ct);
        var weaknesses = await (from answer in db.Answers.AsNoTracking()
            join attempt in db.Attempts on answer.AttemptId equals attempt.Id
            join submission in db.Submissions on attempt.Id equals submission.AttemptId
            join assignment in db.Assignments on submission.AssignmentId equals assignment.Id
            join concept in db.Concepts on answer.ConceptId equals concept.Id
            where assignment.ClassroomId == room && attempt.CompletedAt != null && !answer.Correct &&
                db.Memberships.Any(m => m.ClassroomId == room && m.StudentId == submission.StudentId && m.AcceptedAt != null)
            group submission.StudentId by concept.Name into g
            orderby g.Distinct().Count() descending
            select new { Concept = g.Key, Learners = g.Distinct().Count() }).Take(30).ToArrayAsync(ct);
        return new { Members = members, Submissions = rows.Select(row => new { row.StudentId, row.AssignmentId, row.Score, Completed = row.AttemptId == null || row.Score.HasValue }), Weaknesses = weaknesses };
    }

    private async Task<Assignment> AssignedTo(Guid student, Guid room, Guid assignment, CancellationToken ct) =>
        await db.Assignments.AsNoTracking().SingleOrDefaultAsync(a => a.Id == assignment && a.ClassroomId == room &&
            db.Memberships.Any(m => m.ClassroomId == room && m.StudentId == student && m.AcceptedAt != null), ct) ?? throw RequestProblem.Missing();

    private async Task Owned(Guid teacher, Guid room, CancellationToken ct)
    {
        if (!await db.Classrooms.AnyAsync(c => c.Id == room && c.OwnerId == teacher, ct)) throw RequestProblem.Missing();
    }
}
