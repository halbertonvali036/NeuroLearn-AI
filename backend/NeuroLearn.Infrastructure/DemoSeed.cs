using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using NeuroLearn.Domain;

namespace NeuroLearn.Infrastructure;

public sealed record DemoSeedResult(
    int TeachersCreated, int StudentsCreated, int ClassroomsCreated, int MembershipsCreated,
    int AssignmentsCreated, int SubjectsCreated, IReadOnlyList<string> NewCredentials)
{
    public int ApplicationsCreated { get; init; }
    public int StudentSubjectsCreated { get; init; }
    public int PlansCreated { get; init; }
    public int AttemptsCreated { get; init; }
    public int SubmissionsCreated { get; init; }
    public override string ToString() => $"DemoSeedResult: {TeachersCreated} teachers, {StudentsCreated} students created";
}

/// <summary>Operator-only fictional data. Accounts and their learning records commit together.</summary>
public sealed class DemoSeed(LearningDb db, UserManager<User> users, TimeProvider clock)
{
    public const string Domain = "example.test";
    internal const string SeedClaim = "neurolearn:demo-seed:classrooms-v2";
    private const string CheckIn = "Unit 1 Check-in";
    private const string Worksheet = "Review worksheet";

    private sealed record Lesson(string Name, string Summary, string Prompt, string[] Options, int Correct, string Explanation);
    private sealed record Course(string Name, string Teacher, string[] Students, string[] Topics, Lesson[] Lessons);
    private sealed record Curriculum(Subject Subject, Concept[] Concepts, Question[] Questions);

    // Within each topic the first lesson is the prerequisite for the second.
    private static readonly Course[] Courses =
    [
        new("Computer Science", "Emily Carter",
            ["Oliver Wilson", "Emma Thompson", "Lucas Martin", "Isabella Rossi", "Noah Williams", "Mia Garcia"],
            ["Programming fundamentals", "Algorithms"],
            [
                new("Variables", "A variable gives a name to a value that can change.",
                    "Set x to 4, then assign x + 3 to x. What is x now?", ["1", "3", "4", "7"], 3,
                    "The new value replaces the old one: 4 + 3 = 7."),
                new("Loops", "A loop repeats a block of instructions.",
                    "A counter starts at 1. A loop adds 2 three times. Where does it end?", ["3", "5", "7", "9"], 2,
                    "Three additions of 2 give 1 + 6 = 7."),
                new("Linear search", "Linear search checks items one at a time until a match is found or the list ends.",
                    "How many entries does a linear search check for an absent key in a list of 8?", ["1", "3", "4", "8"], 3,
                    "An absent key requires checking every entry."),
                new("Binary search", "Binary search halves the remaining search range in a sorted list.",
                    "What must be true for ordinary binary search on an array?", ["Sorted", "Even length", "No duplicates", "All positive"], 0,
                    "Sorted order lets us discard one side of the midpoint."),
            ]),
        new("Mathematics", "James Mitchell",
            ["Liam Anderson", "Sophia Brown", "Ethan Clark", "Amelia Davis", "Benjamin Taylor", "Charlotte Lewis"],
            ["Linear equations", "Graphing lines"],
            [
                new("Inverse operations", "Undo addition with subtraction and multiplication with division.",
                    "Solve x + 5 = 12.", ["5", "7", "17", "−7"], 1, "Subtract 5 from both sides: x = 7."),
                new("Two-step equations", "Undo the outer operation before isolating the variable.",
                    "Solve 3x − 4 = 11.", ["3", "5", "7", "9"], 1, "Add 4 to get 3x = 15, then divide by 3."),
                new("Slope", "Slope is the change in y divided by the change in x.",
                    "Find the slope through (1, 2) and (4, 8).", ["1/2", "2", "3", "6"], 1, "The slope is (8 − 2) / (4 − 1) = 2."),
                new("Slope-intercept form", "In y = mx + b, m is the slope and b is the y-intercept.",
                    "What is the y-intercept of y = 2x − 5?", ["−5", "−2", "2", "5"], 0, "Setting x to zero gives y = −5."),
            ]),
        new("Physics", "Sophia Bennett",
            ["Alexander Morgan", "Olivia Walker", "Daniel Scott", "Ava Robinson", "Henry Wright", "Evelyn Hall"],
            ["Motion", "Forces"],
            [
                new("Speed and velocity", "Speed is scalar; velocity includes direction.",
                    "A train travels 150 km in 3 hours. What is its average speed?", ["30 km/h", "45 km/h", "50 km/h", "75 km/h"], 2,
                    "Distance divided by time gives 150 / 3 = 50 km/h."),
                new("Acceleration", "Average acceleration is the change in velocity divided by elapsed time.",
                    "A cyclist speeds up from 2 to 10 m/s in a straight line in 4 s. Find the average acceleration.",
                    ["1 m/s²", "2 m/s²", "4 m/s²", "8 m/s²"], 1, "The velocity change is 8 m/s over 4 s, giving 2 m/s²."),
                new("Balanced forces", "Zero net force means constant velocity.",
                    "A puck moves at constant velocity. What is its net force?", ["Zero", "Its weight", "Increasing", "Opposite to motion"], 0,
                    "Constant velocity means zero acceleration and zero net force."),
                new("Newton's second law", "Net force equals mass times acceleration.",
                    "What net force accelerates 4 kg at 3 m/s²?", ["7 N", "12 N", "16 N", "24 N"], 1, "F = ma = 4 × 3 = 12 N."),
            ]),
        new("English", "Daniel Anderson",
            ["William Young", "Grace Miller", "Sebastian Moore", "Lily Jackson", "Samuel White", "Chloe Harris"],
            ["Sentence structure", "Reading and writing"],
            [
                new("Subjects", "The subject tells us who or what the sentence is about.",
                    "Which word is the subject in 'Birds fly south'?", ["Birds", "fly", "south", "fly south"], 0,
                    "Birds are doing the flying."),
                new("Subject-verb agreement", "A present-tense verb must agree with its subject in number.",
                    "Complete the sentence: The list of books ___ long.", ["are", "is", "were", "be"], 1,
                    "The singular subject 'list' takes the singular verb 'is'."),
                new("Main idea", "The main idea is the central point supported by the details.",
                    "Which term means the central point of a paragraph?", ["Quotation", "Example", "Main idea", "Footnote"], 2,
                    "Examples and quotations can support the main idea."),
                new("Supporting evidence", "Supporting evidence gives readers a specific reason to accept a claim.",
                    "Which detail best supports 'The library is busier this year'?",
                    ["Its walls are blue.", "It has a clock.", "It opened in 1990.", "Visits rose by 30%."], 3,
                    "A rise in visits directly measures increased use."),
            ]),
    ];

    public async Task<DemoSeedResult> ApplyAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var credentials = new List<string>();
        int teachers = 0, students = 0, submissions = 0, studentNumber = 0;
        await using var transaction = await db.BeginLockedTransaction("neurolearn:demo-seed", ct);
        for (var i = 0; i < Courses.Length; i++)
        {
            var course = Courses[i];
            var email = $"demo.teacher{i + 1:00}@{Domain}";
            var teacher = await Account(email, course.Teacher, course, true, i);
            if (teacher.Created)
            {
                AddClassroom(teacher.Id, email, course, now);
                teachers++;
                await db.SaveChangesAsync(ct);
            }

            var room = await db.Classrooms.SingleAsync(c => c.OwnerId == teacher.Id && c.Name == course.Name, ct);
            var assignments = await db.Assignments.Where(a => a.ClassroomId == room.Id).ToListAsync(ct);
            var graded = assignments.Single(a => a.Title == CheckIn && a.IsGraded && a.AssessmentId.HasValue);
            var worksheet = assignments.Single(a => a.Title == Worksheet && !a.IsGraded);
            for (var seat = 0; seat < course.Students.Length; seat++)
            {
                var student = await Account($"demo.student{++studentNumber:00}@{Domain}", course.Students[seat], course, false, seat);
                // The ownership marker and entire student graph were committed in one transaction.
                // Never replay answer evidence or overwrite later progress on a subsequent run.
                if (!student.Created) continue;
                students++;
                db.Memberships.Add(new Membership
                {
                    ClassroomId = room.Id, StudentId = student.Id, CreatedAt = now.AddDays(-13), AcceptedAt = now.AddDays(-12),
                });
                var curriculum = AddCurriculum(student.Id, course, now.AddDays(-11));
                var practice = AddLearningHistory(curriculum, seat, now);
                db.Submissions.Add(new Submission
                {
                    AssignmentId = graded.Id, StudentId = student.Id, AttemptId = practice.Id, CreatedAt = practice.CreatedAt,
                });
                submissions++;
                if (seat < 3)
                {
                    db.Submissions.Add(new Submission { AssignmentId = worksheet.Id, StudentId = student.Id, CreatedAt = now.AddDays(-1) });
                    submissions++;
                }
            }
            await db.SaveChangesAsync(ct);
        }
        await transaction.CommitAsync(ct);
        return new(teachers, students, teachers, students, teachers * 3, teachers + students, credentials)
        {
            ApplicationsCreated = teachers, StudentSubjectsCreated = students, PlansCreated = students,
            AttemptsCreated = students * 2, SubmissionsCreated = submissions,
        };

        async Task<(Guid Id, bool Created)> Account(string email, string name, Course course, bool educator, int index)
        {
            var role = educator ? "Teacher" : "Student";
            var level = educator ? "Postgraduate" : "High school";
            var biography = educator
                ? $"I teach {course.Name} and use weekly check-ins to decide what we review in class."
                : $"I'm studying {course.Name}. " + (index switch
                {
                    0 => "I draw diagrams to connect new ideas.",
                    1 => "I revisit my mistakes each Friday.",
                    2 => "I explain examples to a study partner.",
                    3 => "I use short practice sessions before quizzes.",
                    4 => "I make flashcards for ideas I want to remember.",
                    _ => "I learn best by working through examples with friends.",
                });
            var existing = await users.FindByEmailAsync(email);
            if (existing is not null)
            {
                if (!await db.UserClaims.AnyAsync(c => c.UserId == existing.Id && c.ClaimType == SeedClaim && c.ClaimValue == email, ct)
                    || !await users.IsInRoleAsync(existing, role))
                    throw new InvalidOperationException($"Demo seed account conflict: {email}.");
                var profile = await db.Profiles.SingleAsync(p => p.UserId == existing.Id, ct);
                if (string.IsNullOrWhiteSpace(profile.EducationLevel)) profile.EducationLevel = level;
                if (string.IsNullOrWhiteSpace(profile.Biography)) profile.Biography = biography;
                return (existing.Id, false);
            }

            var password = "Aa1!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(20));
            var user = new User
            {
                Id = Guid.NewGuid(), UserName = email, Email = email, EmailConfirmed = true,
                CreatedAt = now.AddDays(-30), UpdatedAt = now.AddDays(-30),
            };
            Ensure(await users.CreateAsync(user, password));
            Ensure(await users.AddToRoleAsync(user, role));
            db.UserClaims.Add(new IdentityUserClaim<Guid> { UserId = user.Id, ClaimType = SeedClaim, ClaimValue = email });
            db.Profiles.Add(new UserProfile
            {
                UserId = user.Id, Name = name, Goal = educator ? $"Teach {course.Name}" : $"Improve my {course.Name} skills",
                EducationLevel = level, Biography = biography, Plan = educator ? PlanTier.Pro : PlanTier.Free,
            });
            db.Preferences.Add(new UserPreferences { UserId = user.Id });
            credentials.Add($"{email} | {role} | {password}");
            return (user.Id, true);
        }
    }

    private void AddClassroom(Guid owner, string email, Course course, DateTimeOffset now)
    {
        db.TeacherApplications.Add(new TeacherApplication
        {
            OwnerId = owner, Email = email, FullName = course.Teacher, Institution = "Cedar Grove Academy",
            SubjectArea = course.Name, Motivation = $"I want to give my {course.Name} students targeted practice and feedback.",
            Status = TeacherApplicationStatus.Approved, ReviewNote = "Approved for the demo classroom.",
            CreatedAt = now.AddDays(-28), ReviewedAt = now.AddDays(-27), UpdatedAt = now.AddDays(-27),
        });
        var curriculum = AddCurriculum(owner, course, now.AddDays(-20));
        var assessment = new Assessment
        {
            OwnerId = owner, SubjectId = curriculum.Subject.Id, Title = CheckIn, Mode = AssessmentMode.Practice,
            Difficulty = Difficulty.Standard, QuestionLimit = curriculum.Questions.Length, CreatedAt = now.AddDays(-18),
        };
        db.Assessments.Add(assessment);
        var room = new Classroom { OwnerId = owner, Name = course.Name, CreatedAt = now.AddDays(-14) };
        db.Classrooms.Add(room);
        db.Assignments.AddRange(
            new Assignment { ClassroomId = room.Id, Title = CheckIn, AssessmentId = assessment.Id, IsGraded = true,
                CreatedAt = now.AddDays(-6), DueAt = now.AddDays(1) },
            new Assignment { ClassroomId = room.Id, Title = Worksheet, CreatedAt = now.AddDays(-4), DueAt = now.AddDays(4) },
            new Assignment { ClassroomId = room.Id, Title = $"{course.Name} reflection", CreatedAt = now.AddDays(-1), DueAt = now.AddDays(7) });
    }

    private Curriculum AddCurriculum(Guid owner, Course course, DateTimeOffset created)
    {
        var subject = new Subject { OwnerId = owner, Name = course.Name, Description = string.Join(" and ", course.Topics), CreatedAt = created };
        db.Subjects.Add(subject);
        var topics = course.Topics.Select(name => new Topic { SubjectId = subject.Id, Name = name, CreatedAt = created }).ToArray();
        db.Topics.AddRange(topics);
        var concepts = course.Lessons.Select((lesson, i) => new Concept
        {
            TopicId = topics[i / 2].Id, Name = lesson.Name, Summary = lesson.Summary, CreatedAt = created,
        }).ToArray();
        db.Concepts.AddRange(concepts);
        for (var i = 1; i < concepts.Length; i += 2)
            db.Prerequisites.Add(new Prerequisite { ConceptId = concepts[i].Id, RequiredId = concepts[i - 1].Id });
        var questions = course.Lessons.Select((lesson, i) => new Question
        {
            ConceptId = concepts[i].Id, Prompt = lesson.Prompt, Explanation = lesson.Explanation, CorrectOption = lesson.Correct,
            Difficulty = i % 2 == 0 ? Difficulty.Intro : Difficulty.Standard, CreatedAt = created,
            Options = lesson.Options.Select((text, position) => new QuestionOption { Position = position, Text = text }).ToList(),
        }).ToArray();
        db.Questions.AddRange(questions);
        return new(subject, concepts, questions);
    }

    private Attempt AddLearningHistory(Curriculum curriculum, int seat, DateTimeOffset now)
    {
        var (subject, concepts, bank) = curriculum;
        var owner = subject.OwnerId;
        var deck = new Deck { OwnerId = owner, Name = $"{subject.Name} essentials", CreatedAt = now.AddDays(-10) };
        db.Decks.Add(deck);
        db.Cards.AddRange(concepts.Select(c => new Card
        {
            DeckId = deck.Id, ConceptId = c.Id, Front = c.Name, Back = c.Summary, CreatedAt = deck.CreatedAt, NextReview = deck.CreatedAt,
        }));
        var mastery = new Dictionary<Guid, Mastery>();
        Complete(AssessmentMode.Diagnostic, now.AddDays(-9));
        var practice = Complete(AssessmentMode.Practice, now.AddDays(-2));
        db.Mastery.AddRange(mastery.Values);

        var weakest = concepts.MinBy(c => mastery[c.Id].Score)!;
        db.Goals.Add(new LearningGoal { OwnerId = owner, Title = $"Practice {subject.Name} daily", DailyMinutes = 25, CreatedAt = now.AddDays(-8) });
        foreach (var offset in new[] { -7, -5, -3, 1, 3 })
        {
            var concept = offset > 0 ? weakest : concepts[(seat - offset) % concepts.Length];
            var date = DateOnly.FromDateTime(now.UtcDateTime.AddDays(offset));
            var task = new StudyTask
            {
                OwnerId = owner, ConceptId = concept.Id, Title = $"Review {concept.Name}", Date = date, StartMinute = 16 * 60,
                Minutes = 25, Priority = Priority.High, Kind = TaskKind.Study, Generated = true,
                Reason = offset > 0 ? "Review the lowest mastery score from the check-in." : "Practice after the diagnostic.",
                CreatedAt = now.AddDays(-8), CompletedAt = offset < 0 ? date.ToDateTime(new TimeOnly(16, 25), DateTimeKind.Utc) : null,
            };
            db.Tasks.Add(task);
            if (task.CompletedAt is { } finished)
                db.Activity.Add(new LearningActivity { OwnerId = owner, SubjectId = subject.Id, SourceId = task.Id,
                    Kind = "study", Title = task.Title, Minutes = task.Minutes, CreatedAt = finished });
        }
        return practice;

        Attempt Complete(AssessmentMode mode, DateTimeOffset finished)
        {
            var attempt = new Attempt
            {
                OwnerId = owner, SubjectId = subject.Id, Mode = mode, Difficulty = Difficulty.Standard,
                Total = bank.Length, CreatedAt = finished.AddMinutes(-bank.Length), CompletedAt = finished,
            };
            var misses = mode == AssessmentMode.Diagnostic ? 2 + seat % 2 : seat % 3;
            for (var i = 0; i < bank.Length; i++)
            {
                var q = bank[i];
                var miss = (i + seat) % bank.Length < misses;
                var chosen = miss ? (q.CorrectOption + 1) % q.Options.Count : q.CorrectOption;
                attempt.Answers.Add(new AssessmentAnswer
                {
                    AttemptId = attempt.Id, SubmissionId = Guid.NewGuid(), QuestionId = q.Id, ConceptId = q.ConceptId,
                    Sequence = i + 1, NextQuestionId = bank.ElementAtOrDefault(i + 1)?.Id, CreatedAt = attempt.CreatedAt.AddMinutes(i + 1),
                    OptionIndex = chosen, CorrectOptionIndex = q.CorrectOption, Correct = chosen == q.CorrectOption,
                    Explanation = q.Explanation, Difficulty = q.Difficulty,
                });
            }
            foreach (var group in attempt.Answers.GroupBy(a => a.ConceptId))
            {
                if (!mastery.TryGetValue(group.Key, out var row))
                    mastery[group.Key] = row = new Mastery { OwnerId = owner, ConceptId = group.Key, CreatedAt = finished };
                var value = LearningEngine.Update(new(row.Score, row.Evidence),
                    group.Select(a => new Evidence(a.Correct, a.Difficulty)).ToArray(), mode);
                row.Score = value.Score;
                row.Evidence = value.Count;
                row.UpdatedAt = finished;
                db.MasteryHistory.Add(new MasterySample { OwnerId = owner, ConceptId = group.Key, AttemptId = attempt.Id,
                    Score = value.Score, Evidence = value.Count, CreatedAt = finished });
            }
            attempt.Score = LearningEngine.Score(attempt.Answers.Select(a => a.Correct));
            attempt.MasterySnapshot = JsonSerializer.Serialize(mastery.ToDictionary(m => m.Key, m => m.Value.Score));
            db.Attempts.Add(attempt);
            db.Activity.Add(new LearningActivity { OwnerId = owner, SubjectId = subject.Id, SourceId = attempt.Id,
                Kind = "assessment", Title = $"{subject.Name} {mode.ToString().ToLowerInvariant()}", CreatedAt = finished });
            return attempt;
        }
    }

    private static void Ensure(IdentityResult result)
    {
        if (!result.Succeeded) throw new InvalidOperationException("Demo seed failed: " + string.Join(", ", result.Errors.Select(e => e.Code)));
    }
}
