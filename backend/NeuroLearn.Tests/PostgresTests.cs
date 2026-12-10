using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NeuroLearn.Infrastructure;
using Npgsql;
using Xunit;

namespace NeuroLearn.Tests;

public sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("NEUROLEARN_TEST_POSTGRES")))
            Skip = "Set NEUROLEARN_TEST_POSTGRES to a dedicated PostgreSQL database ending in _test.";
    }
}

public sealed class PostgresTests
{
    private static readonly string TestSigningKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
    private static readonly string Password = $"Test-{Guid.NewGuid():N}-16";
    private static readonly string Files = Path.Combine(Path.GetTempPath(), "neurolearn-tests", Guid.NewGuid().ToString("N"));

    [PostgresFact]
    public async Task RegistrationLoginRotationReplayAndLogoutRevokeTokens()
    {
        await using var factory = await Factory();
        using var client = Client(factory);
        await AssertStatus(client.GetAsync("/api/v1/auth/me"), HttpStatusCode.Unauthorized);
        var (account, email, registrationCookie) = await Register(client);
        Assert.Equal("Student", account.GetProperty("account").GetProperty("roles")[0].GetString());
        var (rotated, refreshCookie) = await Call(client, "POST", "/auth/refresh", cookie: registrationCookie);
        Assert.NotEqual(registrationCookie, refreshCookie);
        await AssertStatus(client.SendAsync(Message("POST", "/auth/refresh", cookie: registrationCookie)), HttpStatusCode.Unauthorized);
        Authenticate(client, rotated);
        await AssertStatus(client.GetAsync("/api/v1/auth/me"), HttpStatusCode.Unauthorized);
        await AssertStatus(client.SendAsync(Message("POST", "/auth/refresh", cookie: refreshCookie)), HttpStatusCode.Unauthorized);
        var (login, _) = await Call(client, "POST", "/auth/login", new { email, Password });
        Authenticate(client, login);
        await AssertStatus(client.GetAsync("/api/v1/auth/me"), HttpStatusCode.OK);
        await Call(client, "POST", "/auth/logout");
        await AssertStatus(client.GetAsync("/api/v1/auth/me"), HttpStatusCode.Unauthorized);
    }

    [PostgresFact]
    public async Task SubjectsArePrivateAndCyclesAreRejected()
    {
        await using var factory = await Factory();
        using var owner = Client(factory);
        using var intruder = Client(factory);
        Authenticate(owner, (await Register(owner)).Body);
        Authenticate(intruder, (await Register(intruder)).Body);
        var subject = await Subject(owner);
        await AssertStatus(intruder.GetAsync($"/api/v1/subjects/{subject}"), HttpStatusCode.NotFound);
        await AssertStatus(intruder.DeleteAsync($"/api/v1/subjects/{subject}"), HttpStatusCode.NotFound);
        var one = await Concept(owner, subject, "Loops");
        var two = await Concept(owner, subject, "Recursion", one);
        await AssertStatus(owner.PutAsJsonAsync($"/api/v1/subjects/{subject}/concepts/{one}", new
        {
            name = "Loops", topic = "Fundamentals", summary = "A loop repeats instructions.", prerequisites = new[] { two }
        }), HttpStatusCode.BadRequest);
        await Call(owner, "PUT", $"/subjects/{subject}", new { name = "Updated private subject", description = "", color = "blue" });
        await Call(owner, "DELETE", $"/subjects/{subject}");
        await AssertStatus(owner.GetAsync($"/api/v1/subjects/{subject}"), HttpStatusCode.NotFound);
    }

    [PostgresFact]
    public async Task AssessmentPlanAndActivityAreServerDerivedIdempotentAndSurviveHostRestart()
    {
        var factory = await Factory();
        var client = Client(factory);
        var (_, email, _) = await Register(client);
        var (login, _) = await Call(client, "POST", "/auth/login", new { email, Password });
        Authenticate(client, login);
        var subject = await Subject(client);
        var concept = await Concept(client, subject, "Loops");
        await Call(client, "POST", $"/subjects/{subject}/questions", new
        {
            conceptId = concept, difficulty = "standard", prompt = "How many items?", options = new[] { "Two", "Three" },
            correctOption = 1, explanation = "The collection has three items."
        });
        var (started, _) = await Call(client, "POST", "/assessments/sessions", new { subjectId = subject, difficulty = "standard", mode = "diagnostic" });
        var session = started.GetProperty("sessionId").GetGuid();
        var question = started.GetProperty("question");
        Assert.False(question.TryGetProperty("correctOptionIndex", out _));
        Assert.False(question.TryGetProperty("explanation", out _));
        var questionId = question.GetProperty("id").GetGuid();
        await AssertStatus(client.PostAsJsonAsync($"/api/v1/assessments/sessions/{session}/answers",
            new { questionId = Guid.NewGuid(), optionIndex = 0, submissionId = Guid.NewGuid() }), HttpStatusCode.Conflict);
        var answer = new { questionId, optionIndex = 0, submissionId = Guid.NewGuid() };
        var submitted = await Task.WhenAll(Call(client, "POST", $"/assessments/sessions/{session}/answers", answer),
            Call(client, "POST", $"/assessments/sessions/{session}/answers", answer));
        var (first, _) = submitted[0];
        var (duplicate, _) = submitted[1];
        Assert.Equal(first.GetRawText(), duplicate.GetRawText());
        Assert.Equal(0, first.GetProperty("result").GetProperty("score").GetInt32());
        var (map, _) = await Call(client, "GET", $"/subjects/{subject}/knowledge-map");
        var node = map.GetProperty("nodes")[0];
        Assert.Equal(1, node.GetProperty("evidenceCount").GetInt32());
        Assert.Equal("needsPractice", node.GetProperty("masteryState").GetString());
        var start = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1);
        var (plan, _) = await Call(client, "POST", "/plans", new { startDate = start, days = 1, availableMinutesPerDay = 45 });
        var task = plan.GetProperty("tasks")[0].GetProperty("id").GetGuid();
        await Call(client, "PUT", $"/tasks/{task}/completion", new { done = true });
        await Call(client, "PUT", $"/tasks/{task}/completion", new { done = true });
        client.Dispose();
        await factory.DisposeAsync();
        await using var restarted = await Factory();
        using var newClient = Client(restarted);
        Authenticate(newClient, (await Call(newClient, "POST", "/auth/login", new { email, Password })).Body);
        var (dashboard, _) = await Call(newClient, "GET", "/dashboard");
        Assert.Equal(25, dashboard.GetProperty("weeklyStudyMinutes").GetInt32());
        Assert.Equal(1, dashboard.GetProperty("assessedConcepts").GetInt32());
        var (analytics, _) = await Call(newClient, "GET", "/analytics");
        Assert.Single(analytics.GetProperty("assessments").EnumerateArray());
        Assert.Equal(25, analytics.GetProperty("studyByDay").EnumerateArray().Sum(x => x.GetProperty("minutes").GetInt32()));
    }

    [PostgresFact]
    public async Task PreferencesPersistAllThreeLanguagesAndRejectUnsupportedLanguages()
    {
        await using var factory = await Factory();
        using var client = Client(factory);
        Authenticate(client, (await Register(client)).Body);
        foreach (var language in new[] { "en", "az", "tr" })
        {
            await Call(client, "PUT", "/preferences", new { language, theme = "dark", timeZone = "Asia/Baku" });
            var (state, _) = await Call(client, "GET", "/preferences");
            Assert.Equal(language, state.GetProperty("language").GetString());
        }
        await AssertStatus(client.PutAsJsonAsync("/api/v1/preferences", new { language = "es" }), HttpStatusCode.BadRequest);
    }

    [PostgresFact]
    public async Task DocumentsValidateSignaturesExtractRealTextAndEnforceOwnership()
    {
        await using var factory = await Factory();
        using var owner = Client(factory);
        using var other = Client(factory);
        Authenticate(owner, (await Register(owner)).Body);
        Authenticate(other, (await Register(other)).Body);
        var subject = await Subject(owner);
        using var invalid = Upload(subject, "invalid.pdf", Encoding.UTF8.GetBytes("Not a PDF"));
        await AssertStatus(owner.PostAsync("/api/v1/documents", invalid), HttpStatusCode.BadRequest);
        foreach (var (name, bytes, expected) in new[]
        {
            ("notes.txt", Encoding.UTF8.GetBytes("Fictional UTF-8 study notes."), "Fictional UTF-8 study notes."),
            ("notes.pdf", PdfFixture(), "Fictional PDF lesson")
        })
        {
            using var form = Upload(subject, name, bytes);
            using var upload = await owner.PostAsync("/api/v1/documents", form);
            Assert.Equal(HttpStatusCode.Accepted, upload.StatusCode);
            var doc = (await upload.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            await AssertStatus(other.GetAsync($"/api/v1/documents/{doc}/content"), HttpStatusCode.NotFound);
            await AssertStatus(other.GetAsync($"/api/v1/documents/{doc}/sections"), HttpStatusCode.NotFound);
            var status = "pending";
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(18));
            while (status is "pending" or "processing")
            {
                await Task.Delay(150, deadline.Token);
                status = (await Call(owner, "GET", $"/documents/{doc}")).Body.GetProperty("status").GetString();
            }
            Assert.Equal("completed", status);
            var (sections, _) = await Call(owner, "GET", $"/documents/{doc}/sections");
            Assert.Contains(expected, sections.GetProperty("items")[0].GetProperty("text").GetString());
            Assert.Equal(bytes, await owner.GetByteArrayAsync($"/api/v1/documents/{doc}/content"));
            await Call(owner, "DELETE", $"/documents/{doc}");
            await AssertStatus(owner.GetAsync($"/api/v1/documents/{doc}/content"), HttpStatusCode.NotFound);
        }
    }

    [PostgresFact]
    public async Task ReviewIdempotencyAndNotificationDeduplicationPersist()
    {
        await using var factory = await Factory();
        using var client = Client(factory);
        Authenticate(client, (await Register(client)).Body);
        var deck = (await Call(client, "POST", "/decks", new { name = "Programming review" })).Body.GetProperty("id").GetGuid();
        var card = (await Call(client, "POST", $"/decks/{deck}/cards", new { front = "How?", back = "By repetition." })).Body.GetProperty("id").GetGuid();
        Assert.Single((await Call(client, "GET", $"/decks/{deck}/due")).Body.EnumerateArray());
        var review = new { rating = "good", submissionId = Guid.NewGuid() };
        var first = await Call(client, "POST", $"/decks/{deck}/cards/{card}/reviews", review);
        var retried = await Call(client, "POST", $"/decks/{deck}/cards/{card}/reviews", review);
        Assert.Equal(first.Body.GetRawText(), retried.Body.GetRawText());
        Assert.Equal(1, (await Call(client, "GET", "/flashcard-reviews")).Body.GetProperty("total").GetInt32());
        await Call(client, "POST", "/tasks", new { title = "Today practice", date = DateOnly.FromDateTime(DateTime.UtcNow), minutes = 25, kind = "study", priority = "high" });
        Assert.Equal(1, (await Call(client, "GET", "/notifications")).Body.GetProperty("unread").GetInt32());
        Assert.Equal(1, (await Call(client, "GET", "/notifications")).Body.GetProperty("total").GetInt32());
        await Call(client, "PUT", "/notifications/read-all");
        Assert.Equal(0, (await Call(client, "GET", "/notifications")).Body.GetProperty("unread").GetInt32());
    }

    [PostgresFact]
    public async Task UnconfiguredServicesAreExplicitAndAccountDeletionRevokesAccess()
    {
        await using var factory = await Factory();
        using var client = Client(factory);
        var (body, email, _) = await Register(client);
        Authenticate(client, body);
        await AssertStatus(client.SendAsync(Message("POST", "/auth/forgot-password", new { email })), HttpStatusCode.ServiceUnavailable);
        var conversation = (await Call(client, "POST", "/tutor/conversations", new { title = "Fictional lesson" })).Body.GetProperty("id").GetGuid();
        await AssertStatus(client.PostAsJsonAsync("/api/v1/tutor/turns", new { conversationId = conversation, message = "Explain loops." }), HttpStatusCode.ServiceUnavailable);
        Assert.Empty((await Call(client, "GET", $"/tutor/conversations/{conversation}/messages")).Body.EnumerateArray());
        var focus = (await Call(client, "POST", "/focus-sessions", new { minutes = 1, energy = "Steady" })).Body.GetProperty("id").GetGuid();
        await AssertStatus(client.PutAsJsonAsync($"/api/v1/focus-sessions/{focus}/state", new { status = "completed" }), HttpStatusCode.Conflict);
        await Call(client, "PUT", $"/focus-sessions/{focus}/state", new { status = "paused" });
        await Call(client, "PUT", $"/focus-sessions/{focus}/state", new { status = "running" });
        await Call(client, "PUT", $"/focus-sessions/{focus}/state", new { status = "cancelled" });
        var ownedSubject = await Subject(client);
        var user = body.GetProperty("account").GetProperty("userId").GetGuid();
        await Call(client, "DELETE", "/auth/account", new { Password });
        await AssertStatus(client.GetAsync("/api/v1/auth/me"), HttpStatusCode.Unauthorized);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearningDb>();
        Assert.False(await db.Users.AnyAsync(u => u.Id == user));
        Assert.False(await db.Subjects.AnyAsync(s => s.Id == ownedSubject));
        Assert.False(await db.Focus.AnyAsync(f => f.OwnerId == user));
    }

    [PostgresFact]
    public async Task ClassroomsRequireTeacherAuthorizationAndExplicitLearnerConsent()
    {
        await using var factory = await Factory();
        using var teacher = Client(factory);
        using var student = Client(factory);
        using var unrelated = Client(factory);
        var (teacherAccount, teacherEmail, _) = await Register(teacher);
        var (studentAccount, _, _) = await Register(student);
        Authenticate(student, studentAccount);
        Authenticate(unrelated, (await Register(unrelated)).Body);
        await AssertStatus(student.GetAsync("/api/v1/teacher/classrooms"), HttpStatusCode.Forbidden);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var user = await users.FindByIdAsync(teacherAccount.GetProperty("account").GetProperty("userId").GetGuid().ToString());
            Assert.True((await users.AddToRoleAsync(user!, "Teacher")).Succeeded);
        }
        Authenticate(teacher, (await Call(teacher, "POST", "/auth/login", new { email = teacherEmail, Password })).Body);
        var room = (await Call(teacher, "POST", "/teacher/classrooms", new { name = "Fictional classroom" })).Body.GetProperty("id").GetGuid();
        var subject = await Subject(teacher);
        var concept = await Concept(teacher, subject, "Loops");
        await Call(teacher, "POST", $"/subjects/{subject}/questions", new
        { conceptId = concept, difficulty = "standard", prompt = "How many?", options = new[] { "One", "Three" }, correctOption = 1, explanation = "There are three." });
        var exam = (await Call(teacher, "POST", "/assessments", new
        { subjectId = subject, conceptId = concept, title = "Class test", mode = "diagnostic", difficulty = "standard", questionLimit = 1 })).Body.GetProperty("id").GetGuid();
        var assignment = (await Call(teacher, "POST", $"/teacher/classrooms/{room}/assignments",
            new { title = "Loops diagnostic", dueAt = DateTimeOffset.UtcNow.AddDays(2), assessmentId = exam })).Body.GetProperty("id").GetGuid();
        await Call(teacher, "POST", $"/teacher/classrooms/{room}/memberships", new { studentId = studentAccount.GetProperty("account").GetProperty("userId").GetGuid() });
        await AssertStatus(student.GetAsync($"/api/v1/classrooms/{room}/assignments"), HttpStatusCode.NotFound);
        await Call(student, "PUT", $"/classrooms/{room}/membership");
        await AssertStatus(unrelated.GetAsync($"/api/v1/classrooms/{room}/assignments"), HttpStatusCode.NotFound);
        var started = (await Call(student, "POST", $"/classrooms/{room}/assignments/{assignment}/session")).Body;
        var question = started.GetProperty("question");
        Assert.NotEqual(subject, question.GetProperty("subjectId").GetGuid());
        await AssertStatus(teacher.GetAsync($"/api/v1/subjects/{question.GetProperty("subjectId").GetGuid()}"), HttpStatusCode.NotFound);
        await Call(student, "POST", $"/assessments/sessions/{started.GetProperty("sessionId").GetGuid()}/answers",
            new { questionId = question.GetProperty("id").GetGuid(), optionIndex = 0, submissionId = Guid.NewGuid() });
        var (progress, _) = await Call(teacher, "GET", $"/teacher/classrooms/{room}/progress");
        Assert.True(progress.GetProperty("submissions")[0].GetProperty("completed").GetBoolean());
        Assert.Equal("Loops", progress.GetProperty("weaknesses")[0].GetProperty("concept").GetString());
        await Call(student, "DELETE", $"/classrooms/{room}/membership");
        Assert.Empty((await Call(teacher, "GET", $"/teacher/classrooms/{room}/progress")).Body.GetProperty("submissions").EnumerateArray());
    }

    private static MultipartFormDataContent Upload(Guid subject, string name, byte[] bytes)
    {
        var form = new MultipartFormDataContent();
        form.Add(new StringContent(subject.ToString()), "subjectId");
        form.Add(new ByteArrayContent(bytes), "file", name);
        return form;
    }

    private static byte[] PdfFixture()
    {
        var content = "BT /F1 16 Tf 72 700 Td (Fictional PDF lesson) Tj ET";
        var objects = new[]
        {
            "<< /Type /Catalog /Pages 2 0 R >>", "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>", $"<< /Length {content.Length} >>\nstream\n{content}\nendstream"
        };
        var output = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Length; i++)
        {
            offsets.Add(output.Length);
            output.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = output.Length;
        output.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets) output.Append($"{offset:D10} 00000 n \n");
        output.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(output.ToString());
    }

    private static async Task<WebApplicationFactory<Program>> Factory()
    {
        var connection = Environment.GetEnvironmentVariable("NEUROLEARN_TEST_POSTGRES")!;
        if (!(new NpgsqlConnectionStringBuilder(connection).Database?.EndsWith("_test", StringComparison.Ordinal) ?? false))
            throw new InvalidOperationException("Refusing integration writes to a database not ending in _test.");
        Environment.SetEnvironmentVariable("ConnectionStrings__Main", connection);
        Environment.SetEnvironmentVariable("Jwt__SigningKey", TestSigningKey);
        Environment.SetEnvironmentVariable("Files__Root", Files);
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder.UseEnvironment("Testing"));
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<LearningDb>().Database.MigrateAsync();
        return factory;
    }

    private static HttpClient Client(WebApplicationFactory<Program> factory) => factory.CreateClient(new()
    {
        BaseAddress = new Uri("https://localhost"), HandleCookies = false, AllowAutoRedirect = false
    });

    private static void Authenticate(HttpClient client, JsonElement body) => client.DefaultRequestHeaders.Authorization =
        new AuthenticationHeaderValue("Bearer", body.GetProperty("accessToken").GetString());

    private static async Task<(JsonElement Body, string Email, string Cookie)> Register(HttpClient client)
    {
        var email = $"{Guid.NewGuid():N}@example.test";
        var (body, cookie) = await Call(client, "POST", "/auth/register", new { email, Password, name = "Fictional Learner", role = "Administrator" });
        Assert.NotNull(cookie);
        return (body, email, cookie);
    }

    private static async Task<Guid> Subject(HttpClient client) =>
        (await Call(client, "POST", "/subjects", new { name = "Programming", description = "Private", color = "violet" })).Body.GetProperty("id").GetGuid();

    private static async Task<Guid> Concept(HttpClient client, Guid subject, string name, params Guid[] prerequisites) =>
        (await Call(client, "POST", $"/subjects/{subject}/concepts", new { name, topic = "Fundamentals", summary = "Fictional study notes.", prerequisites }))
        .Body.GetProperty("id").GetGuid();

    private static HttpRequestMessage Message(string method, string path, object? body = null, string? cookie = null)
    {
        var message = new HttpRequestMessage(new HttpMethod(method), $"/api/v1{path}");
        if (body is not null) message.Content = JsonContent.Create(body);
        message.Headers.Add("X-NeuroLearn-Session", "1");
        if (cookie is not null) message.Headers.Add("Cookie", cookie);
        return message;
    }

    private static async Task<(JsonElement Body, string? Cookie)> Call(HttpClient client, string method, string path, object? body = null, string? cookie = null)
    {
        using var message = Message(method, path, body, cookie);
        using var response = await client.SendAsync(message);
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{method} {path}: {(int)response.StatusCode} {content}");
        var refresh = response.Headers.TryGetValues("Set-Cookie", out var values) ? values.Single().Split(';')[0] : null;
        if (content.Length == 0) return (default, refresh);
        using var json = JsonDocument.Parse(content);
        return (json.RootElement.Clone(), refresh);
    }

    private static async Task AssertStatus(Task<HttpResponseMessage> request, HttpStatusCode expected)
    {
        using var response = await request;
        Assert.Equal(expected, response.StatusCode);
    }
}
