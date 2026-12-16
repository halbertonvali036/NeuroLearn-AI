using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using NeuroLearn.Application;
using NeuroLearn.Domain;

namespace NeuroLearn.Infrastructure;

public record ClassroomInput([Required, StringLength(80)] string Name);
public record InviteInput(Guid StudentId);
public record JoinDecision(bool? Accept);
public record AssignmentInput([Required, StringLength(80)] string Title, DateTimeOffset DueAt, Guid? AssessmentId);

public sealed class Classrooms(LearningDb db, AssessmentService assessments, CurriculumService curriculum, TimeProvider clock)
{
    private const int InvitationDays = 7;
    private DateTimeOffset Cutoff => clock.GetUtcNow().AddDays(-InvitationDays);
    private IQueryable<Classroom> ActiveRooms()
    {
        var teachers = TeacherApplications.ActiveTeachers(db);
        return db.Classrooms.Where(c => teachers.Contains(c.OwnerId));
    }

    private async Task RequireTeacher(Guid teacher, CancellationToken ct)
    {
        if (!await TeacherApplications.ActiveTeachers(db).ContainsAsync(teacher, ct))
            throw new RequestProblem(403, "Teacher approval is required.");
    }

    public async Task<object> Create(Guid teacher, ClassroomInput input, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(teacher, ct);
        await RequireTeacher(teacher, ct);
        if (await db.Classrooms.CountAsync(c => c.OwnerId == teacher, ct) >= 20)
            throw RequestProblem.Conflict("Classroom limit reached.");
        var row = new Classroom { OwnerId = teacher, Name = CurriculumService.Required(input.Name, 80) };
        db.Classrooms.Add(row);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new { row.Id, row.Name };
    }

    public async Task<object> List(Guid teacher, CancellationToken ct)
    {
        await RequireTeacher(teacher, ct);
        var cutoff = Cutoff;
        return await db.Classrooms.AsNoTracking().Where(c => c.OwnerId == teacher)
        .OrderBy(c => c.Name).Take(20).Select(c => new
        {
            c.Id, c.Name, c.CreatedAt,
            Students = db.Memberships.Count(m => m.ClassroomId == c.Id && (m.AcceptedAt != null || m.CreatedAt > cutoff)),
            AcceptedStudents = db.Memberships.Count(m => m.ClassroomId == c.Id && m.AcceptedAt != null),
            Assignments = db.Assignments.Count(a => a.ClassroomId == c.Id),
        }).ToArrayAsync(ct);
    }

    public async Task<object> Rename(Guid teacher, Guid room, ClassroomInput input, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(teacher, ct);
        await Owned(teacher, room, ct);
        var row = await db.Classrooms.SingleAsync(c => c.Id == room && c.OwnerId == teacher, ct);
        row.Name = CurriculumService.Required(input.Name, 80);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new { row.Id, row.Name };
    }

    public async Task Delete(Guid teacher, Guid room, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(teacher, ct);
        await Owned(teacher, room, ct);
        await db.Classrooms.Where(c => c.Id == room && c.OwnerId == teacher).ExecuteDeleteAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<object> Roster(Guid teacher, Guid room, CancellationToken ct)
    {
        await Owned(teacher, room, ct);
        var cutoff = Cutoff;
        return await db.Memberships.AsNoTracking().Where(m => m.ClassroomId == room && (m.AcceptedAt != null || m.CreatedAt > cutoff)).Take(200)
            .Select(m => new
            {
                m.Id, m.StudentId, m.RequestedByStudent,
                Name = m.AcceptedAt == null && !m.RequestedByStudent ? "" : db.Profiles.Where(p => p.UserId == m.StudentId).Select(p => p.Name).FirstOrDefault() ?? "Learner",
                ExpiresAt = m.AcceptedAt == null ? m.CreatedAt.AddDays(InvitationDays) : (DateTimeOffset?)null,
                Accepted = m.AcceptedAt != null, m.AcceptedAt, m.CreatedAt
            }).ToArrayAsync(ct);
    }

    public async Task RemoveMember(Guid teacher, Guid room, Guid studentId, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(teacher, ct);
        await Owned(teacher, room, ct);
        var removed = await db.Memberships.Where(m => m.ClassroomId == room && m.StudentId == studentId &&
            (!m.RequestedByStudent || m.AcceptedAt != null)).ExecuteDeleteAsync(ct);
        if (removed == 0) throw RequestProblem.Missing();
        await db.Submissions.Where(s => s.StudentId == studentId &&
            db.Assignments.Any(a => a.Id == s.AssignmentId && a.ClassroomId == room)).ExecuteDeleteAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<object> TeacherAssignments(Guid teacher, Guid room, CancellationToken ct)
    {
        await Owned(teacher, room, ct);
        var submissions = RoomSubmissions(room);
        var assignments = await db.Assignments.AsNoTracking().Where(a => a.ClassroomId == room).OrderBy(a => a.DueAt).Take(100)
            .Select(a => new
            {
                a.Id, a.Title, a.DueAt, IsGraded = a.IsGraded, a.AssessmentId,
                Submissions = submissions.Count(s => s.AssignmentId == a.Id),
                Completed = submissions.Count(s => s.AssignmentId == a.Id && s.Completed),
            }).ToArrayAsync(ct);
        return assignments;
    }

    public async Task DeleteAssignment(Guid teacher, Guid room, Guid assignmentId, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(teacher, ct);
        await Owned(teacher, room, ct);
        var removed = await db.Assignments.Where(a => a.Id == assignmentId && a.ClassroomId == room).ExecuteDeleteAsync(ct);
        if (removed == 0) throw RequestProblem.Missing();
        await transaction.CommitAsync(ct);
    }

    public async Task<object> QuestionBanks(Guid teacher, CancellationToken ct)
    {
        await RequireTeacher(teacher, ct);
        return await (from subject in curriculum.OwnedSubjects(teacher)
                      join topic in db.Topics on subject.Id equals topic.SubjectId
                      join concept in db.Concepts on topic.Id equals concept.TopicId
                      where subject.ArchivedAt == null && !subject.ReadOnly && db.Questions.Any(q => q.ConceptId == concept.Id)
                      orderby subject.Name, topic.Name, concept.Name
                      select new { SubjectId = subject.Id, Subject = subject.Name, Topic = topic.Name, concept.Id, concept.Name,
                          Questions = db.Questions.Count(q => q.ConceptId == concept.Id) }).ToArrayAsync(ct);
    }

    public async Task Invite(Guid teacher, Guid room, Guid student, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(teacher, ct);
        await Owned(teacher, room, ct);
        await AddPending(teacher, room, student, false, ct);
        await db.CommitInbox(transaction, ct);
    }

    public async Task RequestJoin(Guid student, Guid room, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(student, ct);
        await LockRoom(room, ct);
        var classroom = await ActiveRooms().SingleOrDefaultAsync(c => c.Id == room, ct) ?? throw RequestProblem.Missing();
        await AddPending(classroom.OwnerId, room, student, true, ct);
        await db.CommitInbox(transaction, ct);
    }

    private async Task AddPending(Guid teacher, Guid room, Guid student, bool requested, CancellationToken ct)
    {
        var demo = db.UserClaims.Where(c => c.ClaimType == DemoSeed.SeedClaim);
        if (await demo.AnyAsync(c => c.UserId == teacher, ct) != await demo.AnyAsync(c => c.UserId == student, ct))
            throw RequestProblem.Missing();
        if (teacher == student || !await db.Users.AnyAsync(u => u.Id == student && u.DisabledAt == null &&
            db.UserRoles.Any(link => link.UserId == u.Id && db.Roles.Any(r => r.Id == link.RoleId && r.Name == "Student")), ct))
            throw RequestProblem.Missing();
        var cutoff = Cutoff;
        await db.Memberships.Where(m => m.ClassroomId == room && m.AcceptedAt == null && m.CreatedAt <= cutoff).ExecuteDeleteAsync(ct);
        if (!await db.Memberships.AnyAsync(m => m.ClassroomId == room && m.StudentId == student, ct))
        {
            if (await db.Memberships.CountAsync(m => m.ClassroomId == room, ct) >= 200)
                throw RequestProblem.Conflict("Classroom membership limit reached.");
            var pending = new Membership { ClassroomId = room, StudentId = student, CreatedAt = clock.GetUtcNow(), RequestedByStudent = requested };
            db.Memberships.Add(pending);
            db.Audit.Add(new() { OwnerId = requested ? student : teacher, Action = requested ? "classroom.joinRequested" : "classroom.invitationCreated" });
            db.Notify(requested ? teacher : student, requested ? "joinRequest" : "invitation",
                await RoomName(room, ct), pending.Id, room);
        }
    }

    private Task<string> RoomName(Guid room, CancellationToken ct) =>
        db.Classrooms.Where(c => c.Id == room).Select(c => c.Name).SingleAsync(ct);

    public async Task Decide(Guid teacher, Guid room, Guid request, JoinDecision input, CancellationToken ct)
    {
        if (input.Accept is not bool accept) throw RequestProblem.Invalid("Choose a decision.");
        await using var transaction = await db.LockOwner(teacher, ct);
        await Owned(teacher, room, ct);
        var cutoff = Cutoff;
        var member = await db.Memberships.SingleOrDefaultAsync(m => m.Id == request && m.ClassroomId == room &&
            m.RequestedByStudent && m.AcceptedAt == null && m.CreatedAt > cutoff, ct) ?? throw RequestProblem.Missing();
        if (accept) member.AcceptedAt = clock.GetUtcNow();
        else db.Memberships.Remove(member);
        var kind = accept ? "joinAccepted" : "joinRejected";
        db.Notify(member.StudentId, kind, await RoomName(room, ct), member.Id, room);
        db.Audit.Add(new() { OwnerId = teacher, Action = $"classroom.{kind}" });
        await db.CommitInbox(transaction, ct);
    }

    public async Task<object> Memberships(Guid student, CancellationToken ct)
    {
        var cutoff = Cutoff;
        var teachers = TeacherApplications.ActiveTeachers(db);
        return await (from member in db.Memberships.AsNoTracking() join room in db.Classrooms on member.ClassroomId equals room.Id
            let active = teachers.Contains(room.OwnerId)
            where member.StudentId == student && (member.AcceptedAt != null || (active && member.CreatedAt > cutoff))
            orderby member.CreatedAt descending
            select new { room.Id, room.Name, member.AcceptedAt, member.RequestedByStudent, Active = active,
                Teacher = db.Profiles.Where(p => p.UserId == room.OwnerId).Select(p => p.Name).FirstOrDefault() ?? "Teacher",
                ExpiresAt = member.AcceptedAt == null ? member.CreatedAt.AddDays(InvitationDays) : (DateTimeOffset?)null }
        ).ToArrayAsync(ct);
    }

    public async Task Accept(Guid student, Guid room, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(student, ct);
        await LockRoom(room, ct);
        var cutoff = Cutoff;
        var activeRooms = ActiveRooms();
        var member = await db.Memberships.SingleOrDefaultAsync(m => m.ClassroomId == room && m.StudentId == student &&
            (m.AcceptedAt != null || (!m.RequestedByStudent && m.CreatedAt > cutoff)) && activeRooms.Any(c => c.Id == room), ct)
            ?? throw RequestProblem.Missing();
        if (member.AcceptedAt == null)
        {
            member.AcceptedAt = clock.GetUtcNow();
            var classroom = await activeRooms.SingleAsync(c => c.Id == room, ct);
            db.Notify(classroom.OwnerId, "invitationAccepted", classroom.Name, member.Id, room);
        }
        await db.CommitInbox(transaction, ct);
    }

    public async Task Leave(Guid student, Guid room, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(student, ct);
        await LockRoom(room, ct);
        var member = await db.Memberships.SingleOrDefaultAsync(m => m.ClassroomId == room && m.StudentId == student, ct)
            ?? throw RequestProblem.Missing();
        db.Memberships.Remove(member);
        var classroom = await db.Classrooms.SingleAsync(c => c.Id == room, ct);
        db.Notify(classroom.OwnerId, member.AcceptedAt != null ? "memberLeft" : member.RequestedByStudent ? "requestWithdrawn" : "invitationDeclined",
            classroom.Name, member.Id, room);
        await db.Submissions.Where(s => s.StudentId == student && db.Assignments.Any(a => a.Id == s.AssignmentId && a.ClassroomId == room)).ExecuteDeleteAsync(ct);
        await db.CommitInbox(transaction, ct);
    }

    public async Task<object> CreateAssignment(Guid teacher, Guid room, AssignmentInput input, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (input.DueAt <= now || input.DueAt > now.AddYears(1)) throw RequestProblem.Invalid("Set a deadline within the next year.");
        await using var transaction = await db.LockOwner(teacher, ct);
        await Owned(teacher, room, ct);
        if (input.AssessmentId is { } id)
        {
            var assessment = await db.Assessments.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id && a.OwnerId == teacher, ct)
                ?? throw RequestProblem.Missing();
            await curriculum.RequireWritable(teacher, assessment.SubjectId, ct);
        }
        if (await db.Assignments.CountAsync(a => a.ClassroomId == room, ct) >= 100)
            throw RequestProblem.Conflict("Classroom assignment limit reached.");
        var row = new Assignment { ClassroomId = room, AssessmentId = input.AssessmentId, IsGraded = input.AssessmentId.HasValue,
            Title = CurriculumService.Required(input.Title, 80), DueAt = input.DueAt.ToUniversalTime() };
        db.Assignments.Add(row);
        var students = await db.Memberships.Where(m => m.ClassroomId == room && m.AcceptedAt != null).Select(m => m.StudentId).ToListAsync(ct);
        foreach (var student in students) db.Notify(student, "assignment", row.Title, row.Id, room);
        await db.CommitInbox(transaction, ct);
        return new { row.Id, row.Title, row.DueAt, row.AssessmentId };
    }

    public async Task<object> Assignments(Guid member, Guid room, CancellationToken ct)
    {
        if (!await ActiveRooms().AnyAsync(c => c.Id == room &&
            db.Memberships.Any(m => m.ClassroomId == c.Id && m.StudentId == member && m.AcceptedAt != null), ct))
            throw RequestProblem.Missing();
        var submissions = RoomSubmissions(room).Where(s => s.StudentId == member);
        return await db.Assignments.AsNoTracking().Where(a => a.ClassroomId == room).OrderBy(a => a.DueAt)
            .Take(100).Select(a => new { a.Id, a.Title, a.DueAt, IsAssessment = a.IsGraded,
                Started = submissions.Any(s => s.AssignmentId == a.Id),
                Completed = submissions.Any(s => s.AssignmentId == a.Id && s.Completed),
                Score = submissions.Where(s => s.AssignmentId == a.Id).Select(s => s.Score).FirstOrDefault()
            }).ToArrayAsync(ct);
    }

    public async Task<StartResult> StartAssigned(Guid student, Guid room, Guid assignmentId, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(student, ct);
        var assignment = await AssignedTo(student, room, assignmentId, ct);
        if (assignment.AssessmentId is not { } sourceId) throw RequestProblem.Conflict("This assignment is not an assessment.");
        var prior = await db.Submissions.AsNoTracking().SingleOrDefaultAsync(s => s.AssignmentId == assignmentId && s.StudentId == student, ct);
        if (prior?.AttemptId is { } existing) return await assessments.Current(student, existing, ct);
        if (prior != null) throw RequestProblem.Conflict("The assigned attempt is no longer available.");
        var source = await db.Assessments.AsNoTracking().SingleOrDefaultAsync(a => a.Id == sourceId &&
            db.Classrooms.Any(c => c.Id == room && c.OwnerId == a.OwnerId) &&
            db.Subjects.Any(s => s.Id == a.SubjectId && s.OwnerId == a.OwnerId && !s.ReadOnly), ct) ?? throw RequestProblem.Missing();
        if (await db.Subjects.CountAsync(s => s.OwnerId == student, ct) >= 40) throw RequestProblem.Conflict("Subject limit reached.");
        var sourceConcepts = await (
            from c in curriculum.OwnedConcepts(source.OwnerId) join topic in db.Topics on c.TopicId equals topic.Id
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
        {
            var submission = new Submission { AssignmentId = id, StudentId = student };
            db.Submissions.Add(submission);
            var teacher = await ActiveRooms().Where(c => c.Id == room).Select(c => c.OwnerId).SingleAsync(ct);
            db.Notify(teacher, "submission", assignment.Title, submission.Id, room);
        }
        await db.CommitInbox(transaction, ct);
    }

    private sealed class SubmissionStatus
    {
        public Guid StudentId { get; init; }
        public Guid AssignmentId { get; init; }
        public bool Completed { get; init; }
        public int? Score { get; init; }
    }

    private IQueryable<SubmissionStatus> RoomSubmissions(Guid room) =>
        from s in db.Submissions
        join a in db.Assignments on s.AssignmentId equals a.Id
        join attempt in db.Attempts on s.AttemptId equals attempt.Id into attempts
        from attempt in attempts.DefaultIfEmpty()
        where a.ClassroomId == room && db.Memberships.Any(m => m.ClassroomId == room && m.StudentId == s.StudentId && m.AcceptedAt != null)
        let graded = a.IsGraded && attempt != null && attempt.OwnerId == s.StudentId && attempt.CompletedAt != null
        select new SubmissionStatus
        {
            StudentId = s.StudentId, AssignmentId = a.Id,
            Completed = !a.IsGraded || graded, Score = graded ? attempt!.Score : null
        };

    public async Task<object> Progress(Guid teacher, Guid room, CancellationToken ct)
    {
        await Owned(teacher, room, ct);
        var members = await db.Memberships.Where(m => m.ClassroomId == room && m.AcceptedAt != null)
            .Select(m => new { m.StudentId, Name = db.Profiles.Where(p => p.UserId == m.StudentId).Select(p => p.Name).FirstOrDefault() ?? "Learner" })
            .OrderBy(m => m.Name).Take(200).ToArrayAsync(ct);
        var rows = await RoomSubmissions(room).Take(20000).ToArrayAsync(ct);
        var weaknesses = await (from answer in db.Answers.AsNoTracking()
            join attempt in db.Attempts on answer.AttemptId equals attempt.Id
            join submission in db.Submissions on attempt.Id equals submission.AttemptId
            join assignment in db.Assignments on submission.AssignmentId equals assignment.Id
            join concept in db.Concepts on answer.ConceptId equals concept.Id
            where assignment.ClassroomId == room && assignment.IsGraded && attempt.OwnerId == submission.StudentId && attempt.CompletedAt != null && !answer.Correct &&
                db.Memberships.Any(m => m.ClassroomId == room && m.StudentId == submission.StudentId && m.AcceptedAt != null)
            group submission.StudentId by concept.Name into g
            orderby g.Distinct().Count() descending
            select new { Concept = g.Key, Learners = g.Distinct().Count() }).Take(30).ToArrayAsync(ct);
        return new { Members = members, Submissions = rows, Weaknesses = weaknesses };
    }

    private async Task<Assignment> AssignedTo(Guid student, Guid room, Guid assignment, CancellationToken ct)
    {
        await LockRoom(room, ct);
        var activeRooms = ActiveRooms();
        return await db.Assignments.AsNoTracking().SingleOrDefaultAsync(a => a.Id == assignment && a.ClassroomId == room &&
            activeRooms.Any(c => c.Id == room) &&
            db.Memberships.Any(m => m.ClassroomId == room && m.StudentId == student && m.AcceptedAt != null), ct) ?? throw RequestProblem.Missing();
    }

    // Teacher and student writes hold different account locks. Serialize on the room too so
    // revocation cannot race acceptance or leave a submission behind after removal.
    private Task LockRoom(Guid room, CancellationToken ct) => db.LockTransaction($"classroom:{room}", ct);

    private async Task Owned(Guid teacher, Guid room, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction != null) await LockRoom(room, ct);
        if (!await ActiveRooms().AnyAsync(c => c.Id == room && c.OwnerId == teacher, ct)) throw RequestProblem.Missing();
    }
}
