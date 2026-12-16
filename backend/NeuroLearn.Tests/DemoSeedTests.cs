using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using NeuroLearn.Domain;
using NeuroLearn.Infrastructure;
using Npgsql;
using Xunit;

namespace NeuroLearn.Tests;

public sealed class DemoSeedTests
{
    [PostgresFact]
    public Task FirstRunBuildsCompleteClassroomsAndSecondRunPreservesAccounts() =>
        InIsolatedSchema(async (db, users, seed) =>
        {
            var first = await seed.ApplyAsync(default);
            Assert.Equal((4, 24, 4, 24, 12, 28, 4, 36), Counts(first));
            Assert.Equal((24, 24, 48), (first.StudentSubjectsCreated, first.PlansCreated, first.AttemptsCreated));
            Assert.Equal(28, first.NewCredentials.Count);
            db.ChangeTracker.Clear();
            var passwords = new HashSet<string>();
            foreach (var credential in first.NewCredentials)
            {
                var fields = credential.Split(" | ");
                Assert.Equal(3, fields.Length);
                Assert.EndsWith("@example.test", fields[0]);
                var user = await users.FindByEmailAsync(fields[0]);
                Assert.NotNull(user);
                Assert.True(user.EmailConfirmed);
                Assert.Equal(fields[1], Assert.Single(await users.GetRolesAsync(user)));
                Assert.True(passwords.Add(fields[2]));
                Assert.True(await users.CheckPasswordAsync(user, fields[2]));
            }

            var profiles = await db.Profiles.ToDictionaryAsync(p => p.UserId);
            Assert.Equal(28, profiles.Values.Select(p => p.Name).Distinct().Count());
            Assert.All(profiles.Values, profile =>
            {
                Assert.InRange(profile.Biography.Trim().Length, 1, 500);
                Assert.InRange(profile.EducationLevel.Trim().Length, 1, 80);
            });
            Assert.Equal(28, await db.Preferences.CountAsync());
            var applications = await db.TeacherApplications.ToListAsync();
            Assert.Equal(4, applications.Count);
            foreach (var application in applications)
            {
                Assert.Equal(profiles[application.OwnerId].Name, application.FullName);
                var applicant = await db.Users.SingleAsync(u => u.Id == application.OwnerId);
                Assert.Equal(applicant.Email, application.Email);
                Assert.Equal(TeacherApplicationStatus.Approved, application.Status);
                Assert.True(await users.IsInRoleAsync(applicant, "Teacher"));
                Assert.NotNull(application.ReviewedAt);
            }

            (string Subject, string Teacher, string[] Students)[] roster =
            [
                ("Computer Science", "Emily Carter", ["Oliver Wilson", "Emma Thompson", "Lucas Martin", "Isabella Rossi", "Noah Williams", "Mia Garcia"]),
                ("Mathematics", "James Mitchell", ["Liam Anderson", "Sophia Brown", "Ethan Clark", "Amelia Davis", "Benjamin Taylor", "Charlotte Lewis"]),
                ("Physics", "Sophia Bennett", ["Alexander Morgan", "Olivia Walker", "Daniel Scott", "Ava Robinson", "Henry Wright", "Evelyn Hall"]),
                ("English", "Daniel Anderson", ["William Young", "Grace Miller", "Sebastian Moore", "Lily Jackson", "Samuel White", "Chloe Harris"]),
            ];
            var accounts = await db.Users.ToDictionaryAsync(u => u.Email!);
            var rooms = await db.Classrooms.ToArrayAsync();
            Assert.Equal(4, rooms.Length);
            for (var i = 0; i < roster.Length; i++)
            {
                var (subject, teacher, students) = roster[i];
                var room = Assert.Single(rooms, r => r.Name == subject);
                Assert.Equal(teacher, profiles[room.OwnerId].Name);
                Assert.Equal(accounts[$"demo.teacher{i + 1:00}@example.test"].Id, room.OwnerId);
                Assert.Single(applications, a => a.OwnerId == room.OwnerId && a.SubjectArea == subject);
                var members = await db.Memberships.Where(m => m.ClassroomId == room.Id).ToListAsync();
                Assert.Equal(6, members.Count);
                var assignments = await db.Assignments.Where(a => a.ClassroomId == room.Id).ToListAsync();
                Assert.Equal(3, assignments.Count);
                var worksheet = Assert.Single(assignments, a => a.Title == "Review worksheet" && !a.IsGraded);
                Assert.Null(worksheet.AssessmentId);
                var submissions = await db.Submissions.Where(s => s.AssignmentId == worksheet.Id).ToListAsync();
                Assert.Equal(3, submissions.Count);
                foreach (var submission in submissions)
                {
                    Assert.Null(submission.AttemptId);
                    Assert.True(worksheet.CreatedAt <= submission.CreatedAt);
                    Assert.Contains(members, m => m.StudentId == submission.StudentId && m.AcceptedAt <= submission.CreatedAt);
                }
                var graded = Assert.Single(assignments, a => a.IsGraded);
                var assessment = await db.Assessments.SingleAsync(a => a.Id == graded.AssessmentId);
                Assert.Equal(room.OwnerId, assessment.OwnerId);
                Assert.True(await db.Subjects.AnyAsync(s => s.Id == assessment.SubjectId && s.OwnerId == room.OwnerId && s.Name == subject));
                var bank = await db.Questions.Include(q => q.Options).Where(q => db.Concepts.Any(c =>
                    c.Id == q.ConceptId && db.Topics.Any(t => t.Id == c.TopicId && t.SubjectId == assessment.SubjectId))).ToListAsync();
                Assert.InRange(assessment.QuestionLimit, 1, bank.Count);
                Assert.All(bank, q => Assert.Single(q.Options, o => o.Position == q.CorrectOption));
                for (var j = 0; j < students.Length; j++)
                {
                    var student = accounts[$"demo.student{i * 6 + j + 1:00}@example.test"];
                    Assert.Equal(students[j], profiles[student.Id].Name);
                    Assert.Equal("Student", Assert.Single(await users.GetRolesAsync(student)));
                    Assert.Single(members, m => m.StudentId == student.Id && m.AcceptedAt.HasValue);
                    await VerifyStudent(db, student.Id, subject, graded);
                }
            }

            var before = await db.Users.ToDictionaryAsync(u => u.Id, u => u.PasswordHash);
            var edited = profiles.Values.First();
            edited.Biography = "I run a weekend study group.";
            edited.EducationLevel = "";
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            var second = await seed.ApplyAsync(default);
            var restored = await db.Profiles.AsNoTracking().SingleAsync(p => p.UserId == edited.UserId);
            Assert.Equal(edited.Biography, restored.Biography);
            Assert.False(string.IsNullOrWhiteSpace(restored.EducationLevel));
            Assert.Empty(second.NewCredentials);
            Assert.Equal((0, 0, 0, 0, 0, 0, 0, 0), Counts(second));
            Assert.True(await db.Users.AllAsync(u => u.EmailConfirmed));
            var after = await db.Users.ToListAsync();
            Assert.Equal(before.Count, after.Count);
            Assert.All(after, u => Assert.True(before[u.Id] == u.PasswordHash));
            Assert.Equal((0, 0, 0), (second.StudentSubjectsCreated, second.PlansCreated, second.AttemptsCreated));
            Assert.Equal(4, await db.TeacherApplications.CountAsync());
            Assert.Equal(12, await db.Assignments.CountAsync());
            Assert.Equal(28, await db.Subjects.CountAsync());
            Assert.Equal(24, await db.Goals.CountAsync());
            Assert.Equal(56, await db.Prerequisites.CountAsync());
            Assert.Equal(96, await db.Cards.CountAsync());
            Assert.Equal(4, await db.Assessments.CountAsync());
            Assert.Equal(36, await db.Submissions.CountAsync());
            Assert.Equal(48, await db.Attempts.CountAsync());
            Assert.Equal(192, await db.Answers.CountAsync());
            Assert.Equal(96, await db.Mastery.CountAsync());
            Assert.Equal(192, await db.MasteryHistory.CountAsync());
            Assert.Equal(120, await db.Tasks.CountAsync());
            Assert.Equal(120, await db.Activity.CountAsync());
            Assert.False(await db.AiRequests.AnyAsync());
            Assert.False(await db.Conversations.AnyAsync());
            Assert.False(await db.Messages.AnyAsync());
        });

    private static async Task VerifyStudent(LearningDb db, Guid owner, string course, Assignment graded)
    {
        var subject = await db.Subjects.SingleAsync(s => s.OwnerId == owner);
        Assert.Equal(course, subject.Name);
        var concepts = await db.Concepts.Where(c => db.Topics.Any(t => t.Id == c.TopicId && t.SubjectId == subject.Id))
            .Select(c => c.Id).ToArrayAsync();
        Assert.Equal(4, concepts.Length);
        var edges = await db.Prerequisites.Where(p => concepts.Contains(p.ConceptId)).ToListAsync();
        Assert.Equal(2, edges.Count);
        Assert.All(edges, e => Assert.Contains(e.RequiredId, concepts));
        Assert.Equal(4, LearningEngine.Path(concepts, edges.ToDictionary(e => e.ConceptId, e => new[] { e.RequiredId })).Count);
        var deck = await db.Decks.SingleAsync(d => d.OwnerId == owner);
        var cards = await db.Cards.Where(c => c.DeckId == deck.Id).ToListAsync();
        Assert.All(concepts, id => Assert.Single(cards, c => c.ConceptId == id && c.Back.Length > 0));
        Assert.Single(await db.Goals.Where(g => g.OwnerId == owner && g.DailyMinutes == 25).ToListAsync());
        var tasks = await db.Tasks.Where(t => t.OwnerId == owner).ToListAsync();
        Assert.Contains(tasks, t => t.Generated && t.CompletedAt is null);
        var activity = await db.Activity.Where(a => a.OwnerId == owner && a.SubjectId == subject.Id).ToListAsync();
        Assert.Equal(3, activity.Count(a => a.Kind == "study"));
        foreach (var task in tasks.Where(t => t.CompletedAt.HasValue))
            Assert.Single(activity, a => a.Kind == "study" && a.SourceId == task.Id && a.Minutes == task.Minutes);

        var attempts = await db.Attempts.Include(a => a.Answers).Where(a => a.OwnerId == owner).OrderBy(a => a.CompletedAt).ToListAsync();
        Assert.Equal(2, attempts.Count);
        Assert.Equal(AssessmentMode.Diagnostic, attempts[0].Mode);
        Assert.Equal(AssessmentMode.Practice, attempts[1].Mode);
        var submission = await db.Submissions.SingleAsync(s => s.StudentId == owner && s.AssignmentId == graded.Id);
        Assert.Equal(attempts[1].Id, submission.AttemptId);
        var bank = await db.Questions.Where(q => concepts.Contains(q.ConceptId)).ToDictionaryAsync(q => q.Id);
        var samples = await db.MasteryHistory.Where(m => m.OwnerId == owner).ToListAsync();
        var expected = new Dictionary<Guid, MasteryValue>();
        foreach (var attempt in attempts)
        {
            Assert.Equal(subject.Id, attempt.SubjectId);
            Assert.NotNull(attempt.CompletedAt);
            Assert.Single(activity, a => a.Kind == "assessment" && a.SourceId == attempt.Id);
            Assert.Equal(4, attempt.Answers.Count);
            Assert.Equal(attempt.Answers.Count, attempt.Total);
            Assert.Equal(LearningEngine.Score(attempt.Answers.Select(a => a.Correct)), attempt.Score);
            foreach (var answer in attempt.Answers)
            {
                var question = bank[answer.QuestionId];
                Assert.Equal(question.ConceptId, answer.ConceptId);
                Assert.Equal(question.CorrectOption == answer.OptionIndex, answer.Correct);
                Assert.Equal(question.Difficulty, answer.Difficulty);
                var value = LearningEngine.Update(expected.GetValueOrDefault(answer.ConceptId, new MasteryValue(0, 0)),
                    [new Evidence(answer.Correct, question.Difficulty)], attempt.Mode);
                expected[answer.ConceptId] = value;
                var sample = Assert.Single(samples, s => s.AttemptId == attempt.Id && s.ConceptId == answer.ConceptId);
                Assert.Equal((value.Score, value.Count), (sample.Score, sample.Evidence));
            }
        }
        var mastery = await db.Mastery.Where(m => m.OwnerId == owner).ToDictionaryAsync(m => m.ConceptId);
        foreach (var id in concepts)
            Assert.Equal(expected[id], new MasteryValue(mastery[id].Score, mastery[id].Evidence));
    }

    [PostgresFact]
    public Task ReservedEmailCollisionRollsBackWithoutAdoptingOrPromotingAccount() =>
        InIsolatedSchema(async (db, users, seed) =>
        {
            const string email = "demo.teacher02@example.test";
            var existing = new User { Id = Guid.NewGuid(), Email = email, UserName = email };
            Assert.True((await users.CreateAsync(existing)).Succeeded);
            Assert.True((await users.AddToRoleAsync(existing, "Student")).Succeeded);
            var stamp = existing.ConcurrencyStamp;
            await Assert.ThrowsAsync<InvalidOperationException>(() => seed.ApplyAsync(default));
            db.ChangeTracker.Clear();
            var survivor = await db.Users.SingleAsync();
            Assert.Equal(existing.Id, survivor.Id);
            Assert.Equal(stamp, survivor.ConcurrencyStamp);
            Assert.Equal("Student", Assert.Single(await users.GetRolesAsync(survivor)));
            Assert.False(await db.TeacherApplications.AnyAsync());
            Assert.False(await db.UserClaims.AnyAsync());
            Assert.False(await db.Profiles.AnyAsync());
        });

    private static (int, int, int, int, int, int, int, int) Counts(DemoSeedResult result) =>
        (result.TeachersCreated, result.StudentsCreated, result.ClassroomsCreated, result.MembershipsCreated,
            result.AssignmentsCreated, result.SubjectsCreated, result.ApplicationsCreated, result.SubmissionsCreated);

    // Fixed demo emails must never collide with a previous run or the persistent test database's public schema.
    private static async Task InIsolatedSchema(Func<LearningDb, UserManager<User>, DemoSeed, Task> test)
    {
        var settings = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("NEUROLEARN_TEST_POSTGRES")!);
        if (settings.Database?.EndsWith("_test", StringComparison.Ordinal) != true)
            throw new InvalidOperationException("Demo seed tests require a dedicated database ending in _test.");
        var schema = $"demo_seed_{Guid.NewGuid():N}";
        settings.SearchPath = schema;
        settings.Pooling = false;
        await using var connection = new NpgsqlConnection(settings.ConnectionString);
        await connection.OpenAsync();
        await using var create = new NpgsqlCommand($"CREATE SCHEMA {schema}", connection);
        await create.ExecuteNonQueryAsync();
        try
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddDbContext<LearningDb>(options => options.UseNpgsql(connection));
            services.AddIdentityCore<User>(options => options.User.RequireUniqueEmail = true)
                .AddRoles<IdentityRole<Guid>>().AddEntityFrameworkStores<LearningDb>();
            await using var provider = services.BuildServiceProvider();
            await using var scope = provider.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LearningDb>();
            await db.GetService<IRelationalDatabaseCreator>().CreateTablesAsync();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            await test(db, users, new DemoSeed(db, users, TimeProvider.System));
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP SCHEMA {schema} CASCADE", connection);
            await drop.ExecuteNonQueryAsync();
        }
    }
}
