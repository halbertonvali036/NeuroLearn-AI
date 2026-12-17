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
using NeuroLearn.Application;
using NeuroLearn.Domain;
using NeuroLearn.Infrastructure;
using Npgsql;
using Xunit;

namespace NeuroLearn.Tests;

internal static class TestDatabase
{
    // Parallel classes can otherwise discover the same pending migrations on a fresh database.
    private static readonly SemaphoreSlim MigrationGate = new(1, 1);
    private static readonly HashSet<string> Ready = new();

    internal static async Task PrepareAsync(this LearningDb db)
    {
        var connection = db.Database.GetDbConnection();
        if (!connection.Database.EndsWith("_test", StringComparison.Ordinal))
            throw new InvalidOperationException("A dedicated _test database is required.");
        var key = $"{connection.DataSource}/{connection.Database}";
        await MigrationGate.WaitAsync();
        try
        {
            if (Ready.Contains(key)) return;
            await db.Database.MigrateAsync();
            Ready.Add(key);
        }
        finally { MigrationGate.Release(); }
    }
}

public sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("NEUROLEARN_TEST_POSTGRES")))
            Skip = "Set NEUROLEARN_TEST_POSTGRES to a dedicated PostgreSQL database ending in _test.";
    }
}

/// <summary>
/// Shared with <see cref="HybridDocumentContextProviderTests"/> so xUnit runs both sequentially rather than in
/// parallel - both exercise real, un-scoped claim-based background workers (DocumentWorker/DocumentEmbeddingWorker)
/// against the same shared EmbeddingJobs/Jobs tables, and xUnit parallelizes different test classes by default.
/// Without this, one class's worker can claim and resolve the other's seeded job mid-test, which is correct
/// production behavior but makes single-class test assertions nondeterministic. See CLAUDE.md's testing
/// conventions section for the incidents that led here.
/// </summary>
[CollectionDefinition("ClaimBasedWorkers", DisableParallelization = true)]
public sealed class ClaimBasedWorkerCollection;

[Collection("ClaimBasedWorkers")]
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
    public async Task TamperedExpiredAndMalformedAccessTokensAreAllRejected()
    {
        await using var factory = await Factory();
        using var client = Client(factory);
        var (login, _, _) = await Register(client);
        var realToken = login.GetProperty("accessToken").GetString()!;
        var handler = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler();
        var real = handler.ReadJwtToken(realToken);
        var claims = real.Claims;

        string SignWith(Microsoft.IdentityModel.Tokens.SecurityKey key, DateTime? expires = null) =>
            handler.WriteToken(new System.IdentityModel.Tokens.Jwt.JwtSecurityToken(real.Issuer, real.Audiences.Single(), claims,
                (expires ?? real.ValidTo).AddMinutes(-10), expires ?? real.ValidTo,
                new Microsoft.IdentityModel.Tokens.SigningCredentials(key, Microsoft.IdentityModel.Tokens.SecurityAlgorithms.HmacSha256)));

        var wrongKey = new Microsoft.IdentityModel.Tokens.SymmetricSecurityKey(RandomNumberGenerator.GetBytes(48));
        var tampered = SignWith(wrongKey); // forged signature - a genuine attacker who doesn't know Jwt__SigningKey
        var correctKey = new Microsoft.IdentityModel.Tokens.SymmetricSecurityKey(Convert.FromBase64String(TestSigningKey));
        var expired = SignWith(correctKey, DateTime.UtcNow.AddMinutes(-1)); // correctly signed, just past its own expiry

        foreach (var bad in new[] { tampered, expired, "not-a-jwt-at-all", "" })
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bad);
            await AssertStatus(client.GetAsync("/api/v1/auth/me"), HttpStatusCode.Unauthorized);
        }
        // The real token still works - confirms the rejections above are about the token, not a broken route.
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", realToken);
        await AssertStatus(client.GetAsync("/api/v1/auth/me"), HttpStatusCode.OK);
    }

    [PostgresFact]
    public async Task AuthConfigIsPublicAndReflectsFeatureAvailabilityOnly()
    {
        await using var factory = await Factory();
        using var client = Client(factory);
        // No Authorization header at all - this must be reachable by an anonymous visitor deciding which
        // auth UI to show, and it must never require (or accept) credentials to answer that question.
        var response = await client.GetAsync("/api/v1/auth/config");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(body.RootElement.TryGetProperty("googleSignIn", out var google) && google.ValueKind is JsonValueKind.True or JsonValueKind.False);
        Assert.True(body.RootElement.TryGetProperty("emailRegistration", out var emailReg) && emailReg.ValueKind is JsonValueKind.True or JsonValueKind.False);
        Assert.True(body.RootElement.TryGetProperty("passwordRecovery", out var recovery) && recovery.ValueKind is JsonValueKind.True or JsonValueKind.False);
        // Never leaks the token, connection string, or any other configuration value - only these three booleans.
        Assert.Equal(3, body.RootElement.EnumerateObject().Count());
    }

    [PostgresFact]
    public async Task RevokingOtherSessionsEndsEveryOtherSessionButKeepsTheCallersOwn()
    {
        await using var factory = await Factory();
        using var client = Client(factory);
        var (_, email, cookieA) = await Register(client); // session A: registration's own refresh cookie
        var (_, cookieB) = await Call(client, "POST", "/auth/login", new { email, Password }); // session B
        var (loginC, cookieC) = await Call(client, "POST", "/auth/login", new { email, Password }); // session C - this one stays signed in
        Authenticate(client, loginC);
        var (before, _) = await Call(client, "GET", "/auth/sessions");
        Assert.Equal(3, before.GetProperty("activeCount").GetInt32());
        await Call(client, "POST", "/auth/sessions/revoke-others");
        await AssertStatus(client.SendAsync(Message("POST", "/auth/refresh", cookie: cookieA)), HttpStatusCode.Unauthorized);
        await AssertStatus(client.SendAsync(Message("POST", "/auth/refresh", cookie: cookieB)), HttpStatusCode.Unauthorized);
        var (_, rotatedC) = await Call(client, "POST", "/auth/refresh", cookie: cookieC);
        Assert.NotNull(rotatedC);
        var (after, _) = await Call(client, "GET", "/auth/sessions");
        Assert.Equal(1, after.GetProperty("activeCount").GetInt32());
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
        foreach (var language in new[] { "en", "es", "tr" })
        {
            await Call(client, "PUT", "/preferences", new { language, theme = "dark", timeZone = "Asia/Baku" });
            var (state, _) = await Call(client, "GET", "/preferences");
            Assert.Equal(language, state.GetProperty("language").GetString());
        }
        await AssertStatus(client.PutAsJsonAsync("/api/v1/preferences", new { language = "az" }), HttpStatusCode.BadRequest);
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
    public async Task UnconfiguredAiLandsDocumentIntelligenceOnUnavailableNeverFailedOrCompleted()
    {
        await using var factory = await Factory();
        using var client = Client(factory);
        Authenticate(client, (await Register(client)).Body);
        var subject = await Subject(client);
        using var form = Upload(subject, "notes.txt", Encoding.UTF8.GetBytes("Fictional notes about derivatives."));
        using var upload = await client.PostAsync("/api/v1/documents", form);
        var doc = (await upload.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        string status;
        while (true)
        {
            status = (await Call(client, "GET", $"/documents/{doc}/intelligence")).Body.GetProperty("status").GetString()!.ToLowerInvariant();
            if (status is not ("notstarted" or "pending" or "processing")) break;
            await Task.Delay(150, deadline.Token);
        }
        Assert.Equal("unavailable", status);
    }

    [PostgresFact]
    public async Task DocumentIntelligenceStoresAiResultsTheConfirmEndpointIsIdempotentAndOwnershipScoped()
    {
        var topic = "Calculus";
        var firstDoc = Guid.Empty;
        var orchestrator = new ScriptedAiOrchestrator();
        await using var factory = await FactoryWithOrchestrator(orchestrator);
        using var owner = Client(factory);
        using var stranger = Client(factory);
        Authenticate(owner, (await Register(owner)).Body);
        Authenticate(stranger, (await Register(stranger)).Body);
        var subject = await Subject(owner);

        using var goodForm = Upload(subject, "good.txt", Encoding.UTF8.GetBytes("Fictional notes about derivatives."));
        using var goodUpload = await owner.PostAsync("/api/v1/documents", goodForm);
        firstDoc = (await goodUpload.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        orchestrator.ResponseFor[firstDoc] = """
            {"summary":"A document about derivatives.","keywords":["derivative","slope"],
             "concepts":[{"name":"Derivative","summary":"Fictional concept summary."}],
             "prerequisiteSuggestions":["Limits"]}
            """;

        using var badForm = Upload(subject, "bad.txt", Encoding.UTF8.GetBytes("Fictional notes about limits."));
        using var badUpload = await owner.PostAsync("/api/v1/documents", badForm);
        var secondDoc = (await badUpload.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        orchestrator.ResponseFor[secondDoc] = "not valid json {{{";

        foreach (var id in new[] { firstDoc, secondDoc })
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            string status;
            while (true)
            {
                status = (await Call(owner, "GET", $"/documents/{id}/intelligence")).Body.GetProperty("status").GetString()!.ToLowerInvariant();
                if (status is not ("notstarted" or "pending" or "processing")) break;
                await Task.Delay(150, deadline.Token);
            }
            Assert.Equal("completed", status); // malformed AI output degrades to an empty-but-completed result, never "failed"
        }

        var goodResult = (await Call(owner, "GET", $"/documents/{firstDoc}/intelligence")).Body;
        Assert.Equal("A document about derivatives.", goodResult.GetProperty("summary").GetString());
        Assert.Equal("derivative", goodResult.GetProperty("keywords")[0].GetString());
        Assert.Equal("Derivative", goodResult.GetProperty("concepts")[0].GetProperty("name").GetString());

        var badResult = (await Call(owner, "GET", $"/documents/{secondDoc}/intelligence")).Body;
        Assert.Null(badResult.GetProperty("summary").GetString());
        Assert.Empty(badResult.GetProperty("keywords").EnumerateArray());

        await AssertStatus(stranger.SendAsync(Message("GET", $"/documents/{firstDoc}/intelligence")), HttpStatusCode.NotFound);
        var confirmBody = new
        {
            items = new[] { new { name = "Derivative", summary = "Fictional concept summary.", topicName = topic, prerequisiteNames = Array.Empty<string>() } },
        };
        await AssertStatus(stranger.SendAsync(Message("POST", $"/documents/{firstDoc}/concepts/confirm", confirmBody)), HttpStatusCode.NotFound);

        var first = (await Call(owner, "POST", $"/documents/{firstDoc}/concepts/confirm", confirmBody)).Body;
        Assert.Equal("created", first[0].GetProperty("status").GetString());
        var conceptId = first[0].GetProperty("conceptId").GetGuid();

        var second = (await Call(owner, "POST", $"/documents/{firstDoc}/concepts/confirm", confirmBody)).Body;
        Assert.Equal("already_linked", second[0].GetProperty("status").GetString());
        Assert.Equal(conceptId, second[0].GetProperty("conceptId").GetGuid());

        var concepts = (await Call(owner, "GET", $"/subjects/{subject}/concepts")).Body;
        Assert.Single(concepts.EnumerateArray(), c => c.GetProperty("id").GetGuid() == conceptId);
    }

    [PostgresFact]
    public async Task EmbeddingWorkerBackfillsAllChunksAcrossMultipleResumedClaimsAndStampsTheModel()
    {
        var orchestrator = new ScriptedAiOrchestrator();
        await using var factory = await FactoryWithOrchestrator(orchestrator);
        using var client = Client(factory);
        Authenticate(client, (await Register(client)).Body);
        var subject = await Subject(client);

        // ~35,000 chars -> 3 sections (16000/16000/~3000) -> 22 chunks at 1600 chars each, forcing the 20-chunk
        // batch size to span at least two resumed claims rather than finishing in one.
        var text = string.Concat(Enumerable.Repeat("The derivative measures the rate of change. ", 778));
        using var form = Upload(subject, "long.txt", Encoding.UTF8.GetBytes(text));
        using var upload = await client.PostAsync("/api/v1/documents", form);
        var docId = (await upload.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        JsonElement intelligence;
        while (true)
        {
            intelligence = (await Call(client, "GET", $"/documents/{docId}/intelligence")).Body;
            var total = intelligence.GetProperty("chunksTotal").GetInt32();
            var embedded = intelligence.GetProperty("chunksEmbedded").GetInt32();
            if (total > 0 && embedded == total) break;
            await Task.Delay(150, deadline.Token);
        }

        Assert.True(intelligence.GetProperty("chunksTotal").GetInt32() >= 21); // confirms this actually spanned >1 batch of 20
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearningDb>();
        var chunks = await db.Chunks.Where(c => db.Sections.Any(s => s.Id == c.SectionId && s.DocumentId == docId)).ToListAsync();
        Assert.All(chunks, c => Assert.NotNull(c.Embedding));
        Assert.All(chunks, c => Assert.Equal("gemini-embedding-001", c.EmbeddingModel));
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
        using var reviewer = Client(factory);
        var reviewerRegistration = await Register(reviewer);
        await GrantRole(factory, reviewerRegistration.Email, "SuperAdmin");
        Authenticate(reviewer, await Login(reviewer, reviewerRegistration.Email));
        Authenticate(teacher, teacherAccount);
        var application = (await Call(teacher, "POST", "/teacher-applications", new {
            fullName = "Example Teacher", institution = "Example School", subjectArea = "Programming",
            motivation = "I teach programming through practical exercises and guided review."
        })).Body.GetProperty("id").GetGuid();
        static async Task<JsonElement[]> Inbox(HttpClient client, string kind) =>
            (await Call(client, "GET", "/notifications")).Body.GetProperty("items").EnumerateArray()
                .Where(item => item.GetProperty("kind").GetString() == kind).ToArray();
        Assert.Single(await Inbox(reviewer, "teacherApplication"));
        Assert.Empty(await Inbox(unrelated, "teacherApplication"));
        await Call(reviewer, "POST", $"/admin/teacher-applications/{application}/approve", new { note = "approved" });
        Authenticate(teacher, (await Call(teacher, "POST", "/auth/login", new { email = teacherEmail, Password })).Body);
        Assert.Single(await Inbox(teacher, "teacherApproved"));
        var room = (await Call(teacher, "POST", "/teacher/classrooms", new { name = "Fictional classroom" })).Body.GetProperty("id").GetGuid();
        var subject = await Subject(teacher);
        var concept = await Concept(teacher, subject, "Loops");
        await Call(teacher, "POST", $"/subjects/{subject}/questions", new
        { conceptId = concept, difficulty = "standard", prompt = "How many?", options = new[] { "One", "Three" }, correctOption = 1, explanation = "There are three." });
        var exam = (await Call(teacher, "POST", "/assessments", new
        { subjectId = subject, conceptId = concept, title = "Class test", mode = "diagnostic", difficulty = "standard", questionLimit = 1 })).Body.GetProperty("id").GetGuid();
        var assignment = (await Call(teacher, "POST", $"/teacher/classrooms/{room}/assignments",
            new { title = "Loops diagnostic", dueAt = DateTimeOffset.UtcNow.AddDays(2), assessmentId = exam })).Body.GetProperty("id").GetGuid();
        var studentId = studentAccount.GetProperty("account").GetProperty("userId").GetGuid();
        await Call(teacher, "POST", $"/teacher/classrooms/{room}/memberships", new { studentId });
        var pending = (await Call(teacher, "GET", $"/teacher/classrooms/{room}/roster")).Body[0];
        Assert.Equal("", pending.GetProperty("name").GetString());
        Assert.False(pending.TryGetProperty("email", out _));
        await Call(teacher, "DELETE", $"/teacher/classrooms/{room}/memberships/{studentId}");
        await AssertStatus(student.PutAsync($"/api/v1/classrooms/{room}/membership", null), HttpStatusCode.NotFound);
        await Call(teacher, "POST", $"/teacher/classrooms/{room}/memberships", new { studentId });
        await AssertStatus(student.GetAsync($"/api/v1/classrooms/{room}/assignments"), HttpStatusCode.NotFound);
        await Call(student, "PUT", $"/classrooms/{room}/membership");
        await AssertStatus(unrelated.GetAsync($"/api/v1/classrooms/{room}/assignments"), HttpStatusCode.NotFound);
        var started = (await Call(student, "POST", $"/classrooms/{room}/assignments/{assignment}/session")).Body;
        Assert.Empty(await Inbox(teacher, "submission"));
        Assert.Empty(await Inbox(student, "assignment"));
        var question = started.GetProperty("question");
        Assert.NotEqual(subject, question.GetProperty("subjectId").GetGuid());
        await AssertStatus(teacher.GetAsync($"/api/v1/subjects/{question.GetProperty("subjectId").GetGuid()}"), HttpStatusCode.NotFound);
        await Call(student, "POST", $"/assessments/sessions/{started.GetProperty("sessionId").GetGuid()}/answers",
            new { questionId = question.GetProperty("id").GetGuid(), optionIndex = 0, submissionId = Guid.NewGuid() });
        var (progress, _) = await Call(teacher, "GET", $"/teacher/classrooms/{room}/progress");
        Assert.True(progress.GetProperty("submissions")[0].GetProperty("completed").GetBoolean());
        Assert.Equal("Loops", progress.GetProperty("weaknesses")[0].GetProperty("concept").GetString());
        Assert.Single(await Inbox(teacher, "submission"));
        Assert.Single(await Inbox(student, "graded"));
        await Call(student, "DELETE", $"/classrooms/{room}/membership");
        Assert.Empty((await Call(teacher, "GET", $"/teacher/classrooms/{room}/progress")).Body.GetProperty("submissions").EnumerateArray());
        async Task<Guid> Request()
        {
            await Call(student, "POST", $"/classrooms/{room}/requests");
            return (await Call(teacher, "GET", $"/teacher/classrooms/{room}/roster")).Body[0].GetProperty("id").GetGuid();
        }
        var request = await Request();
        Assert.Equal(request, await Request());
        var alert = Assert.Single(await Inbox(teacher, "joinRequest")).GetProperty("id").GetGuid();
        Assert.Empty(await Inbox(unrelated, "joinRequest"));
        await AssertStatus(unrelated.PutAsync($"/api/v1/notifications/{alert}/read", null), HttpStatusCode.NotFound);
        await AssertStatus(student.PutAsync($"/api/v1/classrooms/{room}/membership", null), HttpStatusCode.NotFound);
        await Call(teacher, "PUT", $"/teacher/classrooms/{room}/requests/{request}", new { accept = false });
        Assert.Single(await Inbox(student, "joinRejected"));
        var next = await Request();
        await AssertStatus(teacher.PutAsJsonAsync($"/api/v1/teacher/classrooms/{room}/requests/{request}", new { accept = true }), HttpStatusCode.NotFound);
        await Call(teacher, "PUT", $"/teacher/classrooms/{room}/requests/{next}", new { accept = true });
        Assert.Single(await Inbox(student, "joinAccepted"));
        var task = (await Call(teacher, "POST", $"/teacher/classrooms/{room}/assignments",
            new { title = "Read chapter", dueAt = DateTimeOffset.UtcNow.AddDays(1) })).Body.GetProperty("id").GetGuid();
        Assert.Single(await Inbox(student, "assignment"));
        Assert.Empty(await Inbox(unrelated, "assignment"));
        for (var i = 0; i < 2; i++) await Call(student, "PUT", $"/classrooms/{room}/assignments/{task}/completion");
        Assert.Equal(2, (await Inbox(teacher, "submission")).Length);
        await Call(teacher, "PUT", $"/notifications/{alert}/read");
        Assert.Single(await Inbox(teacher, "joinRequest"), item => item.GetProperty("readAt").ValueKind == JsonValueKind.String);
        await Call(teacher, "PUT", "/notifications/read-all");
        Assert.Equal(0, (await Call(teacher, "GET", "/notifications")).Body.GetProperty("unread").GetInt32());
    }

    [PostgresFact]
    public async Task TutorConversationsAreUnavailableWithoutAKeyButRenameDeleteAndTurnsEnforceOwnership()
    {
        await using var factory = await Factory();
        using var owner = Client(factory);
        using var intruder = Client(factory);
        Authenticate(owner, (await Register(owner)).Body);
        Authenticate(intruder, (await Register(intruder)).Body);
        var conversation = (await Call(owner, "POST", "/tutor/conversations", new { title = "Fictional study chat" })).Body.GetProperty("id").GetGuid();

        await AssertStatus(intruder.SendAsync(Message("PATCH", $"/tutor/conversations/{conversation}", new { title = "Hijacked" })), HttpStatusCode.NotFound);
        await AssertStatus(intruder.SendAsync(Message("DELETE", $"/tutor/conversations/{conversation}")), HttpStatusCode.NotFound);

        // No GEMINI_API_KEY/OPENROUTER_API_KEY is configured in this test environment, so a real turn must report
        // the AI tutor as unavailable rather than silently fabricating a reply — this is the behavior the audit
        // required, exercised here end-to-end through the real route and DI-wired TutorService.
        await AssertStatus(owner.SendAsync(Message("POST", "/tutor/turns", new { message = "Hello", conversationId = conversation })), HttpStatusCode.ServiceUnavailable);

        await Call(owner, "PATCH", $"/tutor/conversations/{conversation}", new { title = "Renamed study chat" });
        var (messagesBefore, _) = await Call(owner, "GET", $"/tutor/conversations/{conversation}/messages");
        Assert.Empty(messagesBefore.EnumerateArray());
        await Call(owner, "DELETE", $"/tutor/conversations/{conversation}");
        await AssertStatus(owner.GetAsync($"/api/v1/tutor/conversations/{conversation}/messages"), HttpStatusCode.NotFound);
    }

    [PostgresFact]
    public async Task TutorStreamUsesWebJsonAndPersistsBeforeTheSingleFinalEvent()
    {
        await using var factory = await FactoryWithOrchestrator(new ScriptedAiOrchestrator());
        using var owner = Client(factory);
        Authenticate(owner, (await Register(owner)).Body);
        var conversationId = (await Call(owner, "POST", "/tutor/conversations", new { title = "Stream check" })).Body.GetProperty("id").GetGuid();
        using var response = await owner.PostAsJsonAsync("/api/v1/tutor/turns/stream", new { conversationId, message = "What is x?" });
        response.EnsureSuccessStatusCode();
        var frames = (await response.Content.ReadAsStringAsync()).Split("\n\n", StringSplitOptions.RemoveEmptyEntries)
            .Select(line => JsonSerializer.Deserialize<JsonElement>(line["data: ".Length..])).ToArray();
        Assert.Single(frames, f => f.GetProperty("isFinal").GetBoolean());
        Assert.True(frames[^1].GetProperty("isFinal").GetBoolean());
        Assert.Equal("Seven.", string.Concat(frames.Select(f => f.GetProperty("deltaText").GetString())));
        var history = (await Call(owner, "GET", $"/tutor/conversations/{conversationId}/messages")).Body;
        Assert.Equal("Seven.", history[1].GetProperty("text").GetString());
    }

    [PostgresFact]
    public async Task DeletingAConversationMakesItsMessagesGenuinelyUnreachableNotJustViaTheOneEndpointTested()
    {
        var orchestrator = new ScriptedAiOrchestrator();
        orchestrator.ResponseFor[Guid.Empty] = """{"reply":"A derivative measures rate of change.","citations":[],"followUps":[]}""";
        await using var factory = await FactoryWithOrchestrator(orchestrator);
        using var owner = Client(factory);
        Authenticate(owner, (await Register(owner)).Body);
        var conversation = (await Call(owner, "POST", "/tutor/conversations", new { title = "Fictional study chat" })).Body.GetProperty("id").GetGuid();
        await Call(owner, "POST", "/tutor/turns", new { message = "What is a derivative?", conversationId = conversation });
        var (messages, _) = await Call(owner, "GET", $"/tutor/conversations/{conversation}/messages");
        Assert.Equal(2, messages.EnumerateArray().Count()); // user + assistant actually persisted

        await Call(owner, "DELETE", $"/tutor/conversations/{conversation}");

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearningDb>();
        Assert.False(await db.Messages.AnyAsync(m => m.ConversationId == conversation)); // gone at the data layer, not just behind the route
    }

    [PostgresFact]
    public async Task DeletingADocumentRemovesItsEmbeddedChunksNotJustTheDocumentRow()
    {
        var orchestrator = new ScriptedAiOrchestrator();
        await using var factory = await FactoryWithOrchestrator(orchestrator);
        using var owner = Client(factory);
        Authenticate(owner, (await Register(owner)).Body);
        var subject = await Subject(owner);
        using var form = Upload(subject, "notes.txt", Encoding.UTF8.GetBytes("Fictional notes about derivatives."));
        using var upload = await owner.PostAsync("/api/v1/documents", form);
        var docId = (await upload.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (true)
        {
            var intel = (await Call(owner, "GET", $"/documents/{docId}/intelligence")).Body;
            if (intel.GetProperty("chunksTotal").GetInt32() > 0 && intel.GetProperty("chunksEmbedded").GetInt32() == intel.GetProperty("chunksTotal").GetInt32()) break;
            await Task.Delay(150, deadline.Token);
        }
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LearningDb>();
            Assert.True(await db.Chunks.AnyAsync(c => db.Sections.Any(s => s.Id == c.SectionId && s.DocumentId == docId) && c.Embedding != null));
        }

        await Call(owner, "DELETE", $"/documents/{docId}");

        await using var finalScope = factory.Services.CreateAsyncScope();
        var finalDb = finalScope.ServiceProvider.GetRequiredService<LearningDb>();
        Assert.False(await finalDb.Chunks.AnyAsync(c => finalDb.Sections.Any(s => s.Id == c.SectionId && s.DocumentId == docId)));
    }

    [PostgresFact]
    public async Task AdminEndpointsRejectStudentsAndAcceptOnlySeededAdministrativeRoles()
    {
        await using var factory = await Factory();
        using var student = Client(factory);
        Authenticate(student, (await Register(student)).Body);

        // Public registration ignores the role field in the request: a self-declared "Administrator" is still a Student.
        using var denied = await student.SendAsync(Message("GET", "/admin/overview"));
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var deniedUsers = await student.SendAsync(Message("GET", "/admin/users"));
        Assert.Equal(HttpStatusCode.Forbidden, deniedUsers.StatusCode);

        // A Teacher is a staff role, not an administrative role: the admin policy still rejects it.
        using var teacher = Client(factory);
        var teacherRegistration = await Register(teacher);
        await GrantRole(factory, teacherRegistration.Email, "Teacher");
        Authenticate(teacher, await Login(teacher, teacherRegistration.Email));
        using var deniedTeacher = await teacher.SendAsync(Message("GET", "/admin/overview"));
        Assert.Equal(HttpStatusCode.Forbidden, deniedTeacher.StatusCode);
        using var deniedTeacherSettings = await teacher.SendAsync(Message("GET", "/admin/settings"));
        Assert.Equal(HttpStatusCode.Forbidden, deniedTeacherSettings.StatusCode);

        using var anonymous = Client(factory);
        using var unauthorized = await anonymous.SendAsync(Message("GET", "/admin/overview"));
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
    }

    [PostgresFact]
    public async Task AdministratorCannotEscalatePrivilegesOrChangePlatformSettingsButSuperAdminCan()
    {
        await using var factory = await Factory();
        using var super = Client(factory);
        var superRegistration = await Register(super);
        await GrantRole(factory, superRegistration.Email, "SuperAdmin");
        var superToken = await Login(super, superRegistration.Email);
        Authenticate(super, superToken);

        using var administrator = Client(factory);
        var administratorRegistration = await Register(administrator);
        await GrantRole(factory, administratorRegistration.Email, "Administrator");
        Authenticate(administrator, await Login(administrator, administratorRegistration.Email));

        using var student = Client(factory);
        var studentRegistration = await Register(student);
        var studentId = studentRegistration.Body.GetProperty("account").GetProperty("userId").GetGuid();
        Authenticate(student, studentRegistration.Body);

        using var overview = await administrator.SendAsync(Message("GET", "/admin/overview"));
        Assert.Equal(HttpStatusCode.OK, overview.StatusCode);

        // An Administrator cannot promote anybody to Administrator/SuperAdmin - only a SuperAdmin may.
        using var escalation = await administrator.SendAsync(Message("PUT", $"/admin/users/{studentId}/roles",
            new { roles = new[] { "Student", "Administrator" } }));
        Assert.Equal(HttpStatusCode.Forbidden, escalation.StatusCode);

        // Nor can an Administrator edit platform settings or delete accounts.
        using var settings = await administrator.SendAsync(Message("PUT", "/admin/settings",
            new { values = new Dictionary<string, string> { ["Platform.SupportEmail"] = "help@example.test" } }));
        Assert.Equal(HttpStatusCode.Forbidden, settings.StatusCode);
        using var deletion = await administrator.SendAsync(Message("DELETE", $"/admin/users/{studentId}"));
        Assert.Equal(HttpStatusCode.Forbidden, deletion.StatusCode);

        // Teacher approval cannot be bypassed by the general-purpose role editor.
        await AssertStatus(super.SendAsync(Message("PUT", $"/admin/users/{studentId}/roles",
            new { roles = new[] { "Student", "Teacher" } })), HttpStatusCode.Forbidden);
        await Call(super, "PUT", $"/admin/users/{studentId}/roles", new { roles = new[] { "Student", "Administrator" } });
        var audit = await Call(super, "GET", "/admin/audit?action=user.rolesChanged&limit=20");
        Assert.True(audit.Body.GetProperty("total").GetInt32() >= 1);

        var settingsUpdate = await Call(super, "PUT", "/admin/settings",
            new { values = new Dictionary<string, string> { ["Platform.SupportEmail"] = "help@example.test" } });
        Assert.Contains(settingsUpdate.Body.EnumerateArray(), item =>
            item.GetProperty("key").GetString() == "Platform.SupportEmail" &&
            item.GetProperty("value").GetString() == "help@example.test");

        // SuperAdmins cannot delete the account they are signed in with.
        var superId = superToken.GetProperty("account").GetProperty("userId").GetGuid();
        using var selfDeletion = await super.SendAsync(Message("DELETE", $"/admin/users/{superId}"));
        Assert.Equal(HttpStatusCode.BadRequest, selfDeletion.StatusCode);
    }

    [PostgresFact]
    public async Task PublishingAnAnnouncementFansOutNotificationsAndFeedbackTriageIsAudited()
    {
        await using var factory = await Factory();
        using var super = Client(factory);
        var superRegistration = await Register(super);
        await GrantRole(factory, superRegistration.Email, "SuperAdmin");
        Authenticate(super, await Login(super, superRegistration.Email));

        using var student = Client(factory);
        Authenticate(student, (await Register(student)).Body);

        // Students submit feedback through the normal authenticated workspace endpoint.
        var feedback = await Call(student, "POST", "/feedback",
            new { category = "content", subject = "Fictional feedback subject", message = "The planner example could be clearer.", rating = 4 });
        var feedbackId = feedback.Body.GetProperty("id").GetGuid();

        // The queue sees it, and a triage decision writes an audit row.
        var queue = await Call(super, "GET", "/admin/feedback?status=open&limit=50");
        Assert.Contains(queue.Body.GetProperty("items").EnumerateArray(), item => item.GetProperty("id").GetGuid() == feedbackId);
        await Call(super, "PATCH", $"/admin/feedback/{feedbackId}", new { status = "resolved", adminNote = "Addressed in the help text." });
        var triageAudit = await Call(super, "GET", "/admin/audit?action=feedback.updated&limit=20");
        Assert.True(triageAudit.Body.GetProperty("total").GetInt32() >= 1);

        var title = $"Fictional announcement {Guid.NewGuid():N}";
        var created = await Call(super, "POST", "/admin/announcements",
            new { title, body = "This is a fictional maintenance notice used by an automated test.", audience = "all" });
        var announcementId = created.Body.GetProperty("id").GetGuid();
        await Call(super, "POST", $"/admin/announcements/{announcementId}/publish");

        // Delivery reuses the existing student notification endpoint rather than a parallel channel.
        var notifications = await Call(student, "GET", "/notifications?limit=50");
        Assert.Contains(notifications.Body.GetProperty("items").EnumerateArray(), item => item.GetProperty("title").GetString() == title);
        var visible = await Call(student, "GET", "/announcements");
        Assert.Contains(visible.Body.EnumerateArray(), item => item.GetProperty("id").GetGuid() == announcementId);

        var published = await Call(super, "GET", "/admin/audit?action=announcement.published&limit=20");
        Assert.True(published.Body.GetProperty("total").GetInt32() >= 1);
    }

    [PostgresFact]
    public async Task AdminAiUsageReportsRecordedUsageAndNeverInventsCost()
    {
        await using var factory = await Factory();
        using var super = Client(factory);
        var registration = await Register(super);
        await GrantRole(factory, registration.Email, "SuperAdmin");
        Authenticate(super, await Login(super, registration.Email));

        var usage = await Call(super, "GET", "/admin/ai/usage?days=30");
        Assert.True(usage.Body.GetProperty("totalRequests").GetInt32() >= 0);
        Assert.True(usage.Body.GetProperty("inputTokens").GetInt64() >= 0);
        Assert.True(usage.Body.GetProperty("byDay").GetArrayLength() >= 0);
        Assert.False(usage.Body.TryGetProperty("cost", out _));
        Assert.False(usage.Body.TryGetProperty("estimatedCost", out _));
    }

    [PostgresFact]
    public async Task EveryAdminReadEndpointTranslatesAndSucceedsForSuperAdmin()
    {
        await using var factory = await Factory();
        using var super = Client(factory);
        var registration = await Register(super);
        await GrantRole(factory, registration.Email, "SuperAdmin");
        Authenticate(super, await Login(super, registration.Email));

        // A Teacher account makes the teachers endpoint exercise its real correlation subqueries instead of
        // returning an empty list, which is where an untranslatable projection would otherwise hide.
        using var teacher = Client(factory);
        var teacherRegistration = await Register(teacher);
        await GrantRole(factory, teacherRegistration.Email, "Teacher");

        // Each of these is a real read endpoint; a projection EF Core cannot translate fails the whole request as a
        // 500, so calling them all is the regression guard for the admin query layer.
        string[] paths =
        [
            "/admin/context", "/admin/overview", "/admin/users?limit=10", "/admin/roles", "/admin/teachers",
            "/admin/ai/usage?days=30", "/admin/documents", "/admin/health", "/admin/audit?limit=10",
            "/admin/announcements?limit=10", "/admin/feedback?limit=10", "/admin/settings"
        ];
        foreach (var path in paths)
        {
            using var response = await super.SendAsync(Message("GET", path));
            Assert.True(response.StatusCode == HttpStatusCode.OK,
                $"{path} returned {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        }

        var teachers = await Call(super, "GET", "/admin/teachers");
        Assert.Contains(teachers.Body.EnumerateArray(), item => item.GetProperty("email").GetString() == teacherRegistration.Email);
    }

    [PostgresFact]
    public async Task RegistrationSettingIsEnforcedByThePublicEndpointAndRestoredAfterwards()
    {
        await using var factory = await Factory();
        using var super = Client(factory);
        var registration = await Register(super);
        await GrantRole(factory, registration.Email, "SuperAdmin");
        Authenticate(super, await Login(super, registration.Email));

        try
        {
            await Call(super, "PUT", "/admin/settings",
                new { values = new Dictionary<string, string> { ["Registration.Enabled"] = "false" } });
            using var closed = Client(factory);
            using var rejected = await closed.SendAsync(Message("POST", "/auth/register",
                new { email = $"{Guid.NewGuid():N}@example.test", password = Password, name = "Fictional Learner" }));
            Assert.Equal(HttpStatusCode.Forbidden, rejected.StatusCode);
        }
        finally
        {
            await Call(super, "PUT", "/admin/settings",
                new { values = new Dictionary<string, string> { ["Registration.Enabled"] = "true" } });
        }

        using var reopened = Client(factory);
        var accepted = await Register(reopened);
        Assert.NotNull(accepted.Body.GetProperty("accessToken").GetString());
    }

    [PostgresFact]
    public async Task GenerationAndExplanationEndpointsEnforceOwnershipAndErrorsNeverLeakInternalDetails()
    {
        var orchestrator = new ScriptedAiOrchestrator();
        await using var factory = await FactoryWithOrchestrator(orchestrator);
        using var owner = Client(factory);
        using var intruder = Client(factory);
        Authenticate(owner, (await Register(owner)).Body);
        Authenticate(intruder, (await Register(intruder)).Body);
        var subject = await Subject(owner);
        var concept = await Concept(owner, subject, "Loops");
        var deck = (await Call(owner, "POST", "/decks", new { name = "AI deck" })).Body.GetProperty("id").GetGuid();

        // --- questions/generate: ownership + real content actually created ---
        orchestrator.ResponseFor[Guid.Empty] = """{"questions":[{"prompt":"What is a loop?","options":["A","B"],"correctOption":0,"explanation":"n/a","sourceReference":null}]}""";
        await AssertStatus(intruder.SendAsync(Message("POST", $"/subjects/{subject}/questions/generate", new { conceptId = concept, difficulty = "standard", count = 1 })), HttpStatusCode.NotFound);
        var genQuestions = (await Call(owner, "POST", $"/subjects/{subject}/questions/generate", new { conceptId = concept, difficulty = "standard", count = 1 })).Body;
        Assert.Equal(1, genQuestions.GetProperty("generated").GetInt32());
        Assert.Single(genQuestions.GetProperty("created").EnumerateArray());

        // --- cards/generate: ownership (another owner's deck id) + preview never writes ---
        orchestrator.ResponseFor[Guid.Empty] = """{"cards":[{"front":"Define a loop","back":"Repeats instructions.","sourceReference":null}]}""";
        await AssertStatus(intruder.SendAsync(Message("POST", $"/decks/{deck}/cards/generate", new { conceptId = concept, count = 1 })), HttpStatusCode.NotFound);
        var genCards = (await Call(owner, "POST", $"/decks/{deck}/cards/generate", new { conceptId = concept, count = 1 })).Body;
        var card = Assert.Single(genCards.EnumerateArray());
        Assert.Equal("Define a loop", card.GetProperty("front").GetString());

        // --- cards/confirm: ownership + actually persists ---
        var confirmBody = new { items = new[] { new { front = card.GetProperty("front").GetString(), back = card.GetProperty("back").GetString(), conceptId = (Guid?)null, sourceReference = (string?)null } } };
        await AssertStatus(intruder.SendAsync(Message("POST", $"/decks/{deck}/cards/confirm", confirmBody)), HttpStatusCode.NotFound);
        var confirmed = (await Call(owner, "POST", $"/decks/{deck}/cards/confirm", confirmBody)).Body;
        Assert.Single(confirmed.EnumerateArray());

        // --- learning-path/explain: ownership + no internal leakage on the unavailable-provider path ---
        var otherSubject = await Subject(intruder);
        await AssertStatus(intruder.SendAsync(Message("GET", $"/subjects/{subject}/learning-path/explain")), HttpStatusCode.NotFound);
        var explainProblem = await owner.GetAsync($"/api/v1/subjects/{otherSubject}/learning-path/explain"); // owner has no access to intruder's subject either, symmetric check
        Assert.Equal(HttpStatusCode.NotFound, explainProblem.StatusCode);
        var problemBody = await explainProblem.Content.ReadFromJsonAsync<JsonElement>();
        var problemText = problemBody.GetRawText();
        Assert.DoesNotContain("Exception", problemText);
        Assert.DoesNotContain("StackTrace", problemText);
        Assert.DoesNotContain("at NeuroLearn.", problemText); // no .NET stack frame text in any error payload
    }

    [PostgresFact]
    public async Task TeacherApplicationsRequireAdminApprovalAndGrantTeacherOnlyAfterApproval()
    {
        await using var factory = await Factory();
        using var applicant = Client(factory);
        using var admin = Client(factory);
        using var super = Client(factory);
        var applicantRegistration = await Register(applicant);
        var applicantId = applicantRegistration.Body.GetProperty("account").GetProperty("userId").GetGuid();
        Authenticate(applicant, applicantRegistration.Body);
        var adminRegistration = await Register(admin);
        await GrantRole(factory, adminRegistration.Email, "Administrator");
        Authenticate(admin, await Login(admin, adminRegistration.Email));
        var superRegistration = await Register(super);
        await GrantRole(factory, superRegistration.Email, "SuperAdmin");
        Authenticate(super, await Login(super, superRegistration.Email));

        var initial = (await Call(applicant, "GET", "/teacher-application")).Body;
        Assert.False(initial.GetProperty("isTeacher").GetBoolean());
        Assert.Equal(JsonValueKind.Null, initial.GetProperty("application").ValueKind);

        await AssertStatus(applicant.PostAsJsonAsync("/api/v1/teacher-applications", new
        {
            fullName = "Fictional Applicant", institution = "Example Academy", subjectArea = "Mathematics", motivation = "short"
        }), HttpStatusCode.BadRequest);

        var submitted = (await Call(applicant, "POST", "/teacher-applications", new
        {
            fullName = "Fictional Applicant", institution = "Example Academy", subjectArea = "Mathematics",
            motivation = "I want to help fictional learners practise algebra with adaptive review and feedback."
        })).Body;
        var applicationId = submitted.GetProperty("id").GetGuid();
        Assert.Equal("Pending", submitted.GetProperty("status").GetString());

        // Submitting never grants access: the applicant stays outside both admin and teacher endpoints.
        await AssertStatus(applicant.GetAsync("/api/v1/admin/teacher-applications"), HttpStatusCode.Forbidden);
        await AssertStatus(applicant.PostAsJsonAsync($"/api/v1/admin/teacher-applications/{applicationId}/approve", new { note = "self" }), HttpStatusCode.Forbidden);
        await AssertStatus(applicant.GetAsync("/api/v1/teacher/classrooms"), HttpStatusCode.Forbidden);

        await AssertStatus(admin.GetAsync("/api/v1/admin/teacher-applications"), HttpStatusCode.Forbidden);
        await AssertStatus(admin.PostAsJsonAsync($"/api/v1/admin/teacher-applications/{applicationId}/approve", new { note = "denied" }), HttpStatusCode.Forbidden);
        var queue = (await Call(super, "GET", "/admin/teacher-applications?status=Pending")).Body;
        Assert.Contains(queue.GetProperty("items").EnumerateArray(), item => item.GetProperty("id").GetGuid() == applicationId);

        var approved = (await Call(super, "POST", $"/admin/teacher-applications/{applicationId}/approve",
            new { note = "Verified the fictional application." })).Body;
        Assert.Equal("Approved", approved.GetProperty("status").GetString());
        await AssertStatus(super.SendAsync(Message("POST", $"/admin/teacher-applications/{applicationId}/approve", new { note = "again" })),
            HttpStatusCode.Conflict);

        // Revoking sessions and rotating the security stamp invalidates the old access token; signing in again
        // picks the newly granted Teacher role up.
        await AssertStatus(applicant.GetAsync("/api/v1/teacher/classrooms"), HttpStatusCode.Unauthorized);
        var refreshed = await Login(applicant, applicantRegistration.Email);
        Assert.Contains(refreshed.GetProperty("account").GetProperty("roles").EnumerateArray(), role => role.GetString() == "Teacher");
        Authenticate(applicant, refreshed);
        var mine = (await Call(applicant, "GET", "/teacher-application")).Body;
        Assert.True(mine.GetProperty("isTeacher").GetBoolean());
        await Call(applicant, "POST", "/teacher/classrooms", new { name = "Fictional Teacher Room" });
        var audit = (await Call(super, "GET", "/admin/audit?action=teacherApplication.approved&limit=20")).Body;
        Assert.True(audit.GetProperty("total").GetInt32() >= 1);
    }

    [PostgresFact]
    public async Task TeacherApplicationWithdrawIsOwnerScopedAndRejectedApplicationsCanBeResubmitted()
    {
        await using var factory = await Factory();
        using var first = Client(factory);
        using var second = Client(factory);
        using var admin = Client(factory);
        var firstRegistration = await Register(first);
        var secondRegistration = await Register(second);
        Authenticate(first, firstRegistration.Body);
        Authenticate(second, secondRegistration.Body);
        var adminRegistration = await Register(admin);
        await GrantRole(factory, adminRegistration.Email, "SuperAdmin");
        Authenticate(admin, await Login(admin, adminRegistration.Email));

        object Application(string motivation) => new
        {
            fullName = "Fictional Applicant", institution = "Example Academy", subjectArea = "Physics", motivation
        };
        var firstApp = (await Call(first, "POST", "/teacher-applications",
            Application("I would like to run a fictional physics classroom with practice assessments."))).Body.GetProperty("id").GetGuid();
        await AssertStatus(second.DeleteAsync($"/api/v1/teacher-applications/{firstApp}"), HttpStatusCode.NotFound);
        await AssertStatus(second.SendAsync(Message("POST", $"/admin/teacher-applications/{firstApp}/reject", new { note = "not yours" })),
            HttpStatusCode.Forbidden);

        var rejected = (await Call(admin, "POST", $"/admin/teacher-applications/{firstApp}/reject",
            new { note = "Please add more detail." })).Body;
        Assert.Equal("Rejected", rejected.GetProperty("status").GetString());
        Assert.Contains((await Call(first, "GET", "/notifications")).Body.GetProperty("items").EnumerateArray(),
            item => item.GetProperty("kind").GetString() == "teacherRejected");
        await AssertStatus(first.SendAsync(Message("DELETE", $"/teacher-applications/{firstApp}")), HttpStatusCode.Conflict);

        var resubmitted = (await Call(first, "POST", "/teacher-applications",
            Application("I have updated my fictional physics classroom plan with more detail for learners."))).Body;
        Assert.NotEqual(firstApp, resubmitted.GetProperty("id").GetGuid());
        Assert.Equal("Pending", resubmitted.GetProperty("status").GetString());
        await Call(first, "DELETE", $"/teacher-applications/{resubmitted.GetProperty("id").GetGuid()}");
        var latest = (await Call(first, "GET", "/teacher-application")).Body.GetProperty("application");
        Assert.Equal("Withdrawn", latest.GetProperty("status").GetString());
    }

    [PostgresFact]
    public async Task ProfilePicturesAreStoredValidatedServedOnlyToSignedInAccountsAndRemovable()
    {
        await using var factory = await Factory();
        using var owner = Client(factory);
        using var stranger = Client(factory);
        using var anonymous = Client(factory);
        var registration = await Register(owner);
        var ownerId = registration.Body.GetProperty("account").GetProperty("userId").GetGuid();
        Authenticate(owner, registration.Body);
        Authenticate(stranger, (await Register(stranger)).Body);

        // Content is validated, not the filename or declared type: SVG/HTML is rejected even named avatar.png.
        await AssertStatus(owner.PutAsync("/api/v1/profile/avatar",
            AvatarForm(Encoding.UTF8.GetBytes("<svg xmlns='http://www.w3.org/2000/svg'><script>alert(1)</script></svg>"), "avatar.png")), HttpStatusCode.BadRequest);
        await AssertStatus(owner.PutAsync("/api/v1/profile/avatar",
            AvatarForm(Encoding.UTF8.GetBytes("<html><body>not an image</body></html>"), "avatar.png")), HttpStatusCode.BadRequest);

        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAACAAAAAgCAYAAABzenr0AAAAAXNSR0IArs4c6QAAAARnQU1BAACxjwv8YQUAAAAJcEhZcwAADsMAAA7DAcdvqGQAAAAaSURBVFhH7cEBAQAAAIIg/69uSEABAAAA7wYQIAABwWAsnwAAAABJRU5ErkJggg==");
        await AssertStatus(owner.PutAsync("/api/v1/profile/avatar", AvatarForm(png[..33], "truncated.png")), HttpStatusCode.BadRequest);
        var uploaded = await owner.PutAsync("/api/v1/profile/avatar", AvatarForm(png, "avatar.png"));
        Assert.Equal(HttpStatusCode.OK, uploaded.StatusCode);
        var uploadBody = await uploaded.Content.ReadFromJsonAsync<JsonElement>();
        var version1 = uploadBody.GetProperty("avatarVersion").GetString();
        Assert.True(uploadBody.GetProperty("hasAvatar").GetBoolean());
        var profile = (await Call(owner, "GET", "/profile")).Body;
        Assert.True(profile.GetProperty("hasAvatar").GetBoolean());
        Assert.Equal(version1, profile.GetProperty("avatarVersion").GetString());

        await AssertStatus(anonymous.GetAsync($"/api/v1/profile/avatar/{ownerId}"), HttpStatusCode.Unauthorized);
        using (var fetched = await stranger.GetAsync($"/api/v1/profile/avatar/{ownerId}"))
        {
            Assert.Equal(HttpStatusCode.OK, fetched.StatusCode);
            Assert.Equal("image/png", fetched.Content.Headers.ContentType?.MediaType);
            Assert.Equal(png, await fetched.Content.ReadAsByteArrayAsync());
        }
        await AssertStatus(stranger.GetAsync($"/api/v1/profile/avatar/{Guid.NewGuid()}"), HttpStatusCode.NotFound);

        var second = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAACgAAAAoCAYAAACM/rhtAAAAAXNSR0IArs4c6QAAAARnQU1BAACxjwv8YQUAAAAJcEhZcwAADsMAAA7DAcdvqGQAAAAcSURBVFhH7cEBAQAAAIIg/69uSEABAAAAAAB8GhkoAAFF1RG0AAAAAElFTkSuQmCC");
        var replaced = await owner.PutAsync("/api/v1/profile/avatar", AvatarForm(second, "new.png"));
        Assert.Equal(HttpStatusCode.OK, replaced.StatusCode);
        var version2 = (await replaced.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("avatarVersion").GetString();
        Assert.NotEqual(version1, version2);
        using (var fetched = await owner.GetAsync($"/api/v1/profile/avatar/{ownerId}"))
            Assert.Equal(second, await fetched.Content.ReadAsByteArrayAsync());

        using (var deleted = await owner.DeleteAsync("/api/v1/profile/avatar"))
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        await AssertStatus(owner.GetAsync($"/api/v1/profile/avatar/{ownerId}"), HttpStatusCode.NotFound);
        Assert.False((await Call(owner, "GET", "/profile")).Body.GetProperty("hasAvatar").GetBoolean());
        using (var deletedAgain = await owner.DeleteAsync("/api/v1/profile/avatar"))
            Assert.Equal(HttpStatusCode.NoContent, deletedAgain.StatusCode);
    }

    [PostgresFact]
    public async Task PlanOverviewIsIllustrativeAndOnlySuperAdminCanAssignPro()
    {
        await using var factory = await Factory();
        using var student = Client(factory);
        using var admin = Client(factory);
        using var super = Client(factory);
        var registration = await Register(student);
        var studentId = registration.Body.GetProperty("account").GetProperty("userId").GetGuid();
        Authenticate(student, registration.Body);
        var adminRegistration = await Register(admin);
        await GrantRole(factory, adminRegistration.Email, "Administrator");
        Authenticate(admin, await Login(admin, adminRegistration.Email));
        var superRegistration = await Register(super);
        await GrantRole(factory, superRegistration.Email, "SuperAdmin");
        Authenticate(super, await Login(super, superRegistration.Email));

        var initial = (await Call(student, "GET", "/account/plan")).Body;
        Assert.Equal("free", initial.GetProperty("currentPlan").GetString());
        Assert.False(initial.GetProperty("paymentsEnabled").GetBoolean());
        Assert.False(initial.GetProperty("proAvailable").GetBoolean());
        var tiers = initial.GetProperty("tiers").EnumerateArray().ToArray();
        Assert.Equal(2, tiers.Length);
        var proTier = tiers.Single(tier => tier.GetProperty("key").GetString() == "pro");
        Assert.Equal("Pro", proTier.GetProperty("name").GetString());
        Assert.Equal("$4.99", proTier.GetProperty("priceLabel").GetString());
        Assert.False(proTier.GetProperty("purchaseAvailable").GetBoolean());
        Assert.False(proTier.GetProperty("current").GetBoolean());
        Assert.True(tiers.Single(tier => tier.GetProperty("key").GetString() == "free").GetProperty("current").GetBoolean());
        Assert.True(initial.GetProperty("dailyAiLimit").GetInt32() > 0);

        // Neither the learner nor a regular Administrator can assign a plan; only SuperAdmin can.
        await AssertStatus(student.PostAsJsonAsync($"/api/v1/admin/users/{studentId}/plan", new { plan = "pro" }), HttpStatusCode.Forbidden);
        await AssertStatus(admin.PostAsJsonAsync($"/api/v1/admin/users/{studentId}/plan", new { plan = "pro" }), HttpStatusCode.Forbidden);
        var changed = (await Call(super, "POST", $"/admin/users/{studentId}/plan", new { plan = "pro" })).Body;
        Assert.Equal("pro", changed.GetProperty("plan").GetString());
        var upgraded = (await Call(student, "GET", "/account/plan")).Body;
        Assert.Equal("pro", upgraded.GetProperty("currentPlan").GetString());
        Assert.True(upgraded.GetProperty("tiers").EnumerateArray().Single(tier => tier.GetProperty("key").GetString() == "pro").GetProperty("current").GetBoolean());
        Assert.Equal("pro", (await Call(student, "GET", "/profile")).Body.GetProperty("plan").GetString());
        var adminDetail = (await Call(super, "GET", $"/admin/users/{studentId}")).Body;
        Assert.Equal("pro", adminDetail.GetProperty("user").GetProperty("plan").GetString());
        var audit = (await Call(super, "GET", "/admin/audit?action=user.planChanged&limit=20")).Body;
        Assert.True(audit.GetProperty("total").GetInt32() >= 1);
        await Call(super, "POST", $"/admin/users/{studentId}/plan", new { plan = "free" });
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

    private static MultipartFormDataContent AvatarForm(byte[] bytes, string fileName)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", fileName);
        return form;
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
        await scope.ServiceProvider.GetRequiredService<LearningDb>().PrepareAsync();
        return factory;
    }

    /// <summary>Scripted, keyed-by-document-id <see cref="IAiOrchestrator"/> double for exercising the real
    /// <see cref="DocumentIntelligenceWorker"/> end-to-end (real claim/storage logic) without any real network call.</summary>
    private sealed class ScriptedAiOrchestrator : IAiOrchestrator
    {
        public bool IsConfigured => true;
        public Dictionary<Guid, string> ResponseFor { get; } = [];

        public Task<AiResponse> GenerateAsync(Guid ownerId, AiPrompt prompt, CancellationToken ct)
        {
            var documentId = prompt.UntrustedSources.Count > 0 ? prompt.UntrustedSources[0].Id : Guid.Empty;
            return Task.FromResult(new AiResponse(ResponseFor.GetValueOrDefault(documentId, "{}"), 10, 5));
        }

        public async IAsyncEnumerable<AiStreamChunk> StreamAsync(Guid ownerId, AiPrompt prompt,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            yield return new("Seven", false, null, null);
            await Task.Yield();
            yield return new(".", true, 5, 2);
        }

        // Deterministic placeholder vector (not used for ranking assertions anywhere this orchestrator is used) —
        // just enough for the embedding worker's end-to-end test to see Embedding/EmbeddingModel actually populated.
        public Task<float[]> EmbedAsync(Guid ownerId, string text, CancellationToken ct) =>
            Task.FromResult(new[] { (float)(text.Length % 97) / 97f });
    }

    private static async Task<WebApplicationFactory<Program>> FactoryWithOrchestrator(IAiOrchestrator orchestrator)
    {
        var connection = Environment.GetEnvironmentVariable("NEUROLEARN_TEST_POSTGRES")!;
        if (!(new NpgsqlConnectionStringBuilder(connection).Database?.EndsWith("_test", StringComparison.Ordinal) ?? false))
            throw new InvalidOperationException("Refusing integration writes to a database not ending in _test.");
        Environment.SetEnvironmentVariable("ConnectionStrings__Main", connection);
        Environment.SetEnvironmentVariable("Jwt__SigningKey", TestSigningKey);
        Environment.SetEnvironmentVariable("Files__Root", Files);
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            // Appended after the app's own registrations, so this wins when IAiOrchestrator is resolved — the
            // standard WebApplicationFactory override pattern, not a hack.
            builder.ConfigureServices(services => services.AddScoped<IAiOrchestrator>(_ => orchestrator));
        });
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<LearningDb>().PrepareAsync();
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

    private static async Task<JsonElement> Login(HttpClient client, string email)
    {
        var (body, _) = await Call(client, "POST", "/auth/login", new { email, password = Password });
        return body;
    }

    /// <summary>Grants a seeded role through the same UserManager the API uses, then revokes the current token so the
    /// caller must sign in again and receive a token carrying the new role claim.</summary>
    private static async Task GrantRole(WebApplicationFactory<Program> factory, string email, string role)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var user = await users.FindByEmailAsync(email);
        Assert.NotNull(user);
        Assert.True((await users.AddToRoleAsync(user!, role)).Succeeded);
        await users.UpdateSecurityStampAsync(user!);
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
