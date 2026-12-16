using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NeuroLearn.Application;
using NeuroLearn.Infrastructure;
using Npgsql;
using Xunit;

namespace NeuroLearn.Tests;

/// <summary>
/// End-to-end coverage for the authentication upgrade: email verification, Google linking and the completed
/// password-reset flow. Runs against the real disposable Postgres database (the test-only endpoints have no
/// meaningful in-memory equivalent), with the mail transport and Google token validator replaced by scripted
/// doubles exactly where an external network would otherwise be required.
/// </summary>
[Collection("ClaimBasedWorkers")]
public sealed class AuthenticationTests
{
    private static readonly string SigningKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
    private static readonly string Password = $"Test-{Guid.NewGuid():N}-16";
    private static readonly string Files = Path.Combine(Path.GetTempPath(), "neurolearn-auth-tests", Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData("en", "Your NeuroLearn verification code", "Reset your NeuroLearn password")]
    [InlineData("es", "Tu código de verificación de NeuroLearn", "Restablece tu contraseña de NeuroLearn")]
    [InlineData("tr", "NeuroLearn doğrulama kodunuz", "NeuroLearn şifrenizi sıfırlayın")]
    public void AuthEmailsMatchTheRecipientsLanguage(string language, string verificationSubject, string resetSubject)
    {
        var verification = AuthEmailTemplates.Verification("student@example.test", "001234", language, lifetimeMinutes: 17);
        var reset = AuthEmailTemplates.PasswordReset("student@example.test", "https://app.example.test/auth/reset", language);
        Assert.Equal(verificationSubject, verification.Subject);
        Assert.Equal(resetSubject, reset.Subject);
        Assert.Contains($"<html lang=\"{language}\">", verification.Html);
        Assert.Contains($"<html lang=\"{language}\">", reset.Html);
        Assert.Contains("001234", verification.Text);
        Assert.Contains("17", verification.Text);
        Assert.Contains("30", reset.Text);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task ResendPostsBrandedHtmlAndTextAndReportsRejectedSends(HttpStatusCode status)
    {
        var key = "re_" + Guid.NewGuid().ToString("N");
        var message = AuthEmailTemplates.Verification("student@example.test", "001234", "es", lifetimeMinutes: 10);
        using var handler = new ResendHandler(async (request, ct) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("https://api.resend.com/emails", request.RequestUri!.AbsoluteUri);
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            Assert.True(request.Headers.Authorization?.Parameter == key);
            using var data = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            Assert.Equal("NeuroLearn AI <no-reply@mail.example.test>", data.RootElement.GetProperty("from").GetString());
            Assert.Equal(message.To, data.RootElement.GetProperty("to")[0].GetString());
            Assert.Equal(message.Subject, data.RootElement.GetProperty("subject").GetString());
            Assert.Equal(message.Html, data.RootElement.GetProperty("html").GetString());
            Assert.Equal(message.Text, data.RootElement.GetProperty("text").GetString());
            return new HttpResponseMessage(status);
        });
        using var http = new HttpClient(handler);
        var sender = new EmailDelivery(Options.Create(new EmailOptions
        {
            Provider = "resend", ResendApiKey = key, FromAddress = "no-reply@mail.example.test"
        }), new EmailClientFactory(http), NullLogger<EmailDelivery>.Instance, TimeProvider.System);

        Assert.True(sender.IsConfigured);
        if (status == HttpStatusCode.OK) await sender.SendAsync(message, CancellationToken.None);
        else
        {
            var error = await Assert.ThrowsAsync<EmailDeliveryException>(() => sender.SendAsync(message, CancellationToken.None));
            Assert.Equal($"Email delivery failed ({(int)status}).", error.Message);
        }
    }

    [PostgresFact]
    public async Task NewRegistrationsRequireTheEmailedCodeBeforeAnySessionExists()
    {
        var mail = new CapturingEmailSender();
        await using var factory = await Factory(new()
        {
            ["Auth:RequireEmailVerification"] = "true", ["Email:Host"] = "smtp.example.test",
            ["Email:FromAddress"] = "no-reply@example.test", ["Email:AppBaseUrl"] = "https://app.example.test"
        }, mail);
        using var client = Client(factory);
        var email = Email();

        var (pending, cookie) = await Call(client, "POST", "/auth/register", new { email, Password, name = "Fictional Learner" });
        Assert.True(pending.GetProperty("verificationRequired").GetBoolean());
        Assert.Equal(email, pending.GetProperty("email").GetString());
        Assert.Null(cookie);
        var (duplicate, duplicateCookie) = await Call(client, "POST", "/auth/register",
            new { email, Password, name = "Fictional Learner" });
        Assert.Equal(pending.GetRawText(), duplicate.GetRawText());
        Assert.Null(duplicateCookie);

        var (status, problem) = await Send(client, "POST", "/auth/login", new { email, Password });
        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Equal("email_verification_required", problem.GetProperty("code").GetString());

        var message = Assert.Single(mail.Messages);
        Assert.Contains("NeuroLearn", message.Subject, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("#6d3bd4", message.Html, StringComparison.Ordinal); // purple brand identity
        var code = Code(message.Text);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LearningDb>();
            var user = await db.Users.SingleAsync(u => u.Email == email);
            var row = await db.EmailCodes.SingleAsync(c => c.OwnerId == user.Id);
            Assert.Equal(64, row.Hash.Length);
            Assert.NotEqual(code, row.Hash);
            Assert.True(row.ExpiresAt > DateTimeOffset.UtcNow.AddMinutes(8));
        }

        var wrong = code == "000000" ? "999999" : "000000";
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(client, "POST", "/auth/verify-email", new { email, code = wrong, Password })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(client, "POST", "/auth/verify-email", new { email, code, password = Password + "wrong" })).Status);
        var (verified, verifiedCookie) = await Call(client, "POST", "/auth/verify-email", new { email, code, Password });
        Assert.False(string.IsNullOrWhiteSpace(verified.GetProperty("accessToken").GetString()));
        Assert.NotNull(verifiedCookie);
        Authenticate(client, verified);
        await AssertStatus(client.GetAsync("/api/v1/auth/me"), HttpStatusCode.OK);

        var (login, _) = await Call(client, "POST", "/auth/login", new { email, Password });
        Assert.NotNull(login.GetProperty("accessToken").GetString());
        var (reusedStatus, reused) = await Send(client, "POST", "/auth/verify-email", new { email, code, Password });
        var (unknownStatus, unknown) = await Send(client, "POST", "/auth/verify-email", new { email = Email(), code, Password });
        Assert.Equal(HttpStatusCode.BadRequest, reusedStatus);
        Assert.Equal(unknownStatus, reusedStatus);
        Assert.Equal(unknown.GetProperty("code").GetString(), reused.GetProperty("code").GetString());

        // An already-confirmed account is never emailed again, and the resend endpoint still answers generically.
        var (resent, _) = await Call(client, "POST", "/auth/resend-verification", new { email });
        Assert.NotNull(resent.GetProperty("message").GetString());
        Assert.Single(mail.Messages);
    }

    [PostgresFact]
    public async Task FiveFailedAttemptsInvalidateTheCodeAndResendIsPaced()
    {
        var mail = new CapturingEmailSender();
        var clock = new TestClock();
        await using var factory = await Factory(new()
        {
            ["Auth:RequireEmailVerification"] = "true", ["Email:Host"] = "smtp.example.test",
            ["Email:FromAddress"] = "no-reply@example.test", ["Email:AppBaseUrl"] = "https://app.example.test",
            ["Auth:Codes:ResendCooldownSeconds"] = "1"
        }, mail, clock: clock);
        using var client = Client(factory);
        var email = Email();
        await Call(client, "POST", "/auth/register", new { email, Password, name = "Fictional Learner" });
        var code = Code(Assert.Single(mail.Messages).Text);

        // The cooldown suppresses a repeat send but still returns the same generic acknowledgement.
        await Call(client, "POST", "/auth/resend-verification", new { email });
        Assert.Single(mail.Messages);

        var wrong = code == "000000" ? "999999" : "000000";
        for (var attempt = 0; attempt < 5; attempt++)
            Assert.Equal(HttpStatusCode.BadRequest, (await Send(client, "POST", "/auth/verify-email", new { email, code = wrong, Password })).Status);
        // Correct code after the attempt budget is spent must be rejected too.
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(client, "POST", "/auth/verify-email", new { email, code, Password })).Status);

        // The resend route never reveals whether the address exists.
        var (unknown, _) = await Call(client, "POST", "/auth/resend-verification", new { email = Email() });
        Assert.NotNull(unknown.GetProperty("message").GetString());

        clock.Advance(TimeSpan.FromSeconds(2));
        await Call(client, "POST", "/auth/resend-verification", new { email });
        Assert.Equal(2, mail.Messages.Count);
        var replacement = Code(mail.Messages[^1].Text);
        var (accepted, cookie) = await Call(client, "POST", "/auth/verify-email", new { email, code = replacement, Password });
        Assert.NotNull(cookie);
        Assert.NotNull(accepted.GetProperty("accessToken").GetString());
    }

    [PostgresFact]
    public async Task VerificationExpiresAndResendsStopAtTheHourlyCap()
    {
        var mail = new CapturingEmailSender();
        var clock = new TestClock();
        await using var factory = await Factory(new()
        {
            ["Auth:RequireEmailVerification"] = "true", ["Auth:Codes:LifetimeMinutes"] = "1",
            ["Auth:Codes:MaxSendsPerHour"] = "2"
        }, mail, clock: clock);
        using var client = Client(factory);
        var email = Email();
        await Call(client, "POST", "/auth/register", new { email, Password, name = "Fictional Learner" });
        var expired = Code(Assert.Single(mail.Messages).Text);
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Send(client, "POST", "/auth/verify-email", new { email, code = expired, Password })).Status);
        await Call(client, "POST", "/auth/resend-verification", new { email });
        clock.Advance(TimeSpan.FromMinutes(1));
        await Call(client, "POST", "/auth/resend-verification", new { email });
        Assert.Equal(2, mail.Messages.Count);
        clock.Advance(TimeSpan.FromHours(1));
        await Call(client, "POST", "/auth/resend-verification", new { email });
        Assert.Equal(3, mail.Messages.Count);
    }

    [PostgresFact]
    public async Task GoogleCreatesOneStudentAndLinksOnlyConfirmedLocalAccounts()
    {
        var google = new ScriptedGoogleValidator();
        var mail = new CapturingEmailSender();
        await using var factory = await Factory(new()
        {
            ["Auth:RequireEmailVerification"] = "true", ["Email:Host"] = "smtp.example.test",
            ["Email:FromAddress"] = "no-reply@example.test", ["Email:AppBaseUrl"] = "https://app.example.test"
        }, mail, google);
        using var client = Client(factory);

        var googleEmail = Email();
        var googleSubject = $"google-{Guid.NewGuid():N}";
        google.Identities["credential-new"] = new(googleSubject, googleEmail, "Google Learner", true, true);
        var (first, cookie) = await Call(client, "POST", "/auth/google", new { credential = "credential-new" });
        Assert.Equal("Student", first.GetProperty("account").GetProperty("roles")[0].GetString());
        var userId = first.GetProperty("account").GetProperty("userId").GetGuid();
        Assert.NotNull(cookie);

        // A repeat sign-in resolves through the linked Google login and never creates a duplicate account.
        var (second, _) = await Call(client, "POST", "/auth/google", new { credential = "credential-new" });
        Assert.Equal(userId, second.GetProperty("account").GetProperty("userId").GetGuid());
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LearningDb>();
            var stored = await db.Users.SingleAsync(u => u.Id == userId);
            Assert.Equal(googleEmail, stored.Email);
            Assert.Equal(1, await db.Users.CountAsync(u => u.Email == googleEmail));
            Assert.True(stored.EmailConfirmed);
        }

        // A locally registered but unconfirmed mailbox cannot be taken over by a Google identity.
        var localEmail = Email();
        await Call(client, "POST", "/auth/register", new { email = localEmail, Password, name = "Local Learner" });
        google.Identities["credential-unverified-local"] = new($"google-{Guid.NewGuid():N}", localEmail, "Local Learner", true, true);
        var (blockedStatus, blocked) = await Send(client, "POST", "/auth/google", new { credential = "credential-unverified-local" });
        Assert.Equal(HttpStatusCode.Conflict, blockedStatus);
        Assert.Equal("account_email_unverified", blocked.GetProperty("code").GetString());

        // Once the mailbox is confirmed, linking is safe and reuses the same account.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LearningDb>();
            var local = await db.Users.SingleAsync(u => u.Email == localEmail);
            local.EmailConfirmed = true;
            await db.SaveChangesAsync();
            var users = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<User>>();
            Assert.True((await users.AddToRoleAsync(local, "Teacher")).Succeeded);
        }
        google.Identities["third-party-mailbox"] = new($"google-{Guid.NewGuid():N}", localEmail, "Stale mailbox", true, false);
        var (thirdPartyStatus, thirdParty) = await Send(client, "POST", "/auth/google", new { credential = "third-party-mailbox" });
        Assert.Equal(HttpStatusCode.BadRequest, thirdPartyStatus);
        Assert.Equal("google_email_not_authoritative", thirdParty.GetProperty("code").GetString());
        var (linked, _) = await Call(client, "POST", "/auth/google", new { credential = "credential-unverified-local" });
        Assert.NotEqual(userId, linked.GetProperty("account").GetProperty("userId").GetGuid());
        Assert.Contains("Teacher", linked.GetProperty("account").GetProperty("roles").EnumerateArray().Select(role => role.GetString()));
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LearningDb>();
            Assert.Equal(1, await db.Users.CountAsync(u => u.Email == localEmail));
        }

        google.Identities["credential-unverified-google"] = new($"google-{Guid.NewGuid():N}", Email(), "Unverified", false, false);
        var (unverified, problem) = await Send(client, "POST", "/auth/google", new { credential = "credential-unverified-google" });
        Assert.Equal(HttpStatusCode.BadRequest, unverified);
        Assert.Equal("google_email_unverified", problem.GetProperty("code").GetString());

        // Without a client ID the endpoint says so explicitly instead of accepting the credential.
        await using var unconfigured = await Factory();
        using var plain = Client(unconfigured);
        Assert.Equal(HttpStatusCode.ServiceUnavailable,
            (await Send(plain, "POST", "/auth/google", new { credential = "anything" })).Status);
    }

    [PostgresFact]
    public async Task PasswordResetSendsALinkRevokesPriorSessionsAndDoesNotEnumerate()
    {
        var providerStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var providerReleased = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var mail = new CapturingEmailSender(async ct =>
        {
            providerStarted.TrySetResult();
            await providerReleased.Task.WaitAsync(ct);
        });
        await using var factory = await Factory(new()
        {
            ["Email:Host"] = "smtp.example.test", ["Email:FromAddress"] = "no-reply@example.test",
            ["Email:AppBaseUrl"] = "https://app.example.test"
        }, mail);
        using var client = Client(factory);
        var email = Email();
        var (registration, registrationCookie) = await Call(client, "POST", "/auth/register", new { email, Password, name = "Fictional Learner" });

        // Unknown addresses and eligible addresses receive the same acknowledgement, and no message is invented.
        var (unknown, _) = await Call(client, "POST", "/auth/forgot-password", new { email = Email() });
        Assert.Empty(mail.Messages);
        Assert.NotNull(unknown.GetProperty("message").GetString());
        var (known, _) = await Call(client, "POST", "/auth/forgot-password", new { email }).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(unknown.GetRawText(), known.GetRawText());
        await providerStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(mail.Messages);
        providerReleased.SetResult();
        await mail.WaitForMessage();
        Assert.Single(mail.Messages);

        var resetMessage = mail.Messages[^1];
        Assert.Contains("reset", resetMessage.Subject, StringComparison.OrdinalIgnoreCase);
        var token = ResetToken(resetMessage);

        var newPassword = $"Reset-{Guid.NewGuid():N}-16";
        await Call(client, "POST", "/auth/reset-password", new { email, password = newPassword, token });
        // The token is single use.
        var (reusedStatus, reused) = await Send(client, "POST", "/auth/reset-password", new { email, password = newPassword, token });
        var (unknownStatus, unknownReset) = await Send(client, "POST", "/auth/reset-password", new { email = Email(), password = newPassword, token });
        Assert.Equal(HttpStatusCode.BadRequest, reusedStatus);
        Assert.Equal(reusedStatus, unknownStatus);
        Assert.Equal(reused.GetProperty("detail").GetString(), unknownReset.GetProperty("detail").GetString());
        // Every prior refresh family is revoked.
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await Send(client, "POST", "/auth/refresh", cookie: registrationCookie)).Status);
        Authenticate(client, registration);
        await AssertStatus(client.GetAsync("/api/v1/auth/me"), HttpStatusCode.Unauthorized);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(client, "POST", "/auth/login", new { email, Password })).Status);
        var (login, _) = await Call(client, "POST", "/auth/login", new { email, password = newPassword });
        Assert.NotNull(login.GetProperty("accessToken").GetString());
    }

    [PostgresFact]
    public async Task RecoveryCapsSendsKeepsGoogleOnlyAccountsPasswordlessAndAllowsLinkedPasswordAccounts()
    {
        var mail = new CapturingEmailSender();
        var google = new ScriptedGoogleValidator();
        var clock = new TestClock();
        await using var factory = await Factory(new() { ["Auth:Codes:MaxSendsPerHour"] = "2" }, mail, google, clock);
        using var client = Client(factory);
        var googleOnly = Email();
        google.Identities["google-only"] = new($"google-{Guid.NewGuid():N}", googleOnly, "Google Learner", true, true);
        await Call(client, "POST", "/auth/google", new { credential = "google-only" });
        var linked = Email();
        await Call(client, "POST", "/auth/register", new { email = linked, Password, name = "Linked Learner" });
        google.Identities["linked"] = new($"google-{Guid.NewGuid():N}", linked, "Linked Learner", true, true);
        var (linkedSession, _) = await Call(client, "POST", "/auth/google", new { credential = "linked" });

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var user = await users.FindByEmailAsync(googleOnly) ?? throw new InvalidOperationException("Missing test user.");
            var oldToken = WebEncoders.Base64UrlEncode(System.Text.Encoding.UTF8.GetBytes(await users.GeneratePasswordResetTokenAsync(user)));
            Assert.Equal(HttpStatusCode.BadRequest,
                (await Send(client, "POST", "/auth/reset-password", new { email = googleOnly, password = Password, token = oldToken })).Status);
        }

        async Task SendRecovery(string address)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<Sessions>()
                .SendPasswordReset(address, "https://app.example.test/auth/reset", CancellationToken.None);
        }

        await SendRecovery(googleOnly);
        Assert.Empty(mail.Messages);
        await Task.WhenAll(SendRecovery(linked), SendRecovery(linked.ToUpperInvariant()));
        Assert.Single(mail.Messages);
        clock.Advance(TimeSpan.FromMinutes(1));
        await SendRecovery(linked);
        var token = ResetToken(mail.Messages[^1]);
        clock.Advance(TimeSpan.FromMinutes(1));
        await SendRecovery(linked);
        Assert.Equal(2, mail.Messages.Count);

        var newPassword = $"Reset-{Guid.NewGuid():N}-16";
        await Call(client, "POST", "/auth/reset-password", new { email = linked, password = newPassword, token });
        var (googleSession, _) = await Call(client, "POST", "/auth/google", new { credential = "linked" });
        var (passwordSession, _) = await Call(client, "POST", "/auth/login", new { email = linked, password = newPassword });
        var linkedId = linkedSession.GetProperty("account").GetProperty("userId").GetGuid();
        Assert.Equal(linkedId, googleSession.GetProperty("account").GetProperty("userId").GetGuid());
        Assert.Equal(linkedId, passwordSession.GetProperty("account").GetProperty("userId").GetGuid());
    }

    [PostgresFact]
    public async Task ExpiredResetTokenLeavesTheOldPasswordAndSessionInPlace()
    {
        var mail = new CapturingEmailSender();
        await using var factory = await Factory(new() { ["Email:AppBaseUrl"] = "https://app.example.test" },
            mail, resetTokenLifetime: TimeSpan.Zero);
        using var client = Client(factory);
        var email = Email();
        var (session, _) = await Call(client, "POST", "/auth/register", new { email, Password, name = "Fictional Learner" });
        await Call(client, "POST", "/auth/forgot-password", new { email });
        await mail.WaitForMessage();
        var token = ResetToken(Assert.Single(mail.Messages));
        var password = $"Reset-{Guid.NewGuid():N}-16";
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(client, "POST", "/auth/reset-password", new { email, password, token })).Status);
        Authenticate(client, session);
        await AssertStatus(client.GetAsync("/api/v1/auth/me"), HttpStatusCode.OK);
        await Call(client, "POST", "/auth/login", new { email, Password });
    }

    [PostgresFact]
    public async Task PublicEmailRequestsAreRateLimitedWithoutCheckingAccountExistence()
    {
        var mail = new CapturingEmailSender();
        await using var factory = await Factory(new() { ["Email:AppBaseUrl"] = "https://app.example.test" }, mail);
        using var client = Client(factory);
        for (var request = 0; request < 10; request++)
        {
            var (status, _) = await Send(client, "POST", "/auth/forgot-password", new { email = Email() });
            Assert.Equal(HttpStatusCode.Accepted, status);
        }

        using var message = Message("POST", "/auth/forgot-password", new { email = Email() });
        message.Headers.Add("X-Real-IP", "203.0.113.1");
        using var response = await client.SendAsync(message);
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.NotNull(response.Headers.RetryAfter);
    }

    [PostgresFact]
    public async Task TrustedProxyHeaderPartitionsRateLimitsByForwardedClientIpNotTheProxyItself()
    {
        // Auth:TrustProxyClientIpHeader is read eagerly from builder.Configuration before the host is built
        // (same as the connection string), so - unlike options bound lazily through IOptions<T> - it must be
        // supplied as a process environment variable rather than through Factory()'s in-memory config overlay,
        // which only takes effect after that eager read has already happened.
        Environment.SetEnvironmentVariable("Auth__TrustProxyClientIpHeader", "X-Forwarded-For");
        try
        {
            var mail = new CapturingEmailSender();
            await using var factory = await Factory(new() { ["Email:AppBaseUrl"] = "https://app.example.test" }, mail);
            using var client = Client(factory);

            async Task<HttpStatusCode> ForgotPassword(string? forwardedFor)
            {
                using var message = Message("POST", "/auth/forgot-password", new { email = Email() });
                if (forwardedFor is not null) message.Headers.Add("X-Forwarded-For", forwardedFor);
                using var response = await client.SendAsync(message);
                return response.StatusCode;
            }

            for (var request = 0; request < 10; request++)
                Assert.Equal(HttpStatusCode.Accepted, await ForgotPassword("198.51.100.5"));
            // Same forwarded client IP, 11th request: exhausted.
            Assert.Equal(HttpStatusCode.TooManyRequests, await ForgotPassword("198.51.100.5"));
            // A comma-separated hop chain still resolves to the first (client) address, so this hits the same bucket.
            Assert.Equal(HttpStatusCode.TooManyRequests, await ForgotPassword("198.51.100.5, 10.0.0.1"));
            // A different forwarded client IP behind the same proxy gets its own, unexhausted bucket.
            Assert.Equal(HttpStatusCode.Accepted, await ForgotPassword("198.51.100.9"));
        }
        finally
        {
            Environment.SetEnvironmentVariable("Auth__TrustProxyClientIpHeader", null);
        }
    }

    [PostgresFact]
    public async Task MigrationEndpointRequiresTheConfiguredTokenAndIsIdempotent()
    {
        await using var factory = await Factory(new() { ["Operations:MigrationToken"] = "test-only-migration-secret" });
        using var client = Client(factory);

        using var noHeader = await client.PostAsync("/ops/migrate", null);
        Assert.Equal(HttpStatusCode.NotFound, noHeader.StatusCode);

        using var wrongToken = new HttpRequestMessage(HttpMethod.Post, "/ops/migrate");
        wrongToken.Headers.Add("X-Migration-Token", "not-the-secret");
        using var wrongResponse = await client.SendAsync(wrongToken);
        Assert.Equal(HttpStatusCode.NotFound, wrongResponse.StatusCode);

        using var correctToken = new HttpRequestMessage(HttpMethod.Post, "/ops/migrate");
        correctToken.Headers.Add("X-Migration-Token", "test-only-migration-secret");
        using var okResponse = await client.SendAsync(correctToken);
        Assert.Equal(HttpStatusCode.OK, okResponse.StatusCode);
        // Factory() already migrated this database during setup, so a second call is a harmless no-op - the
        // same idempotency guarantee the --migrate CLI flag relies on, now reachable without shell access.
        var body = await okResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Empty(body.GetProperty("applied").EnumerateArray());
    }

    [PostgresFact]
    public async Task MigrationEndpointIsDisabledEntirelyWithoutAConfiguredToken()
    {
        await using var factory = await Factory();
        using var client = Client(factory);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/ops/migrate");
        request.Headers.Add("X-Migration-Token", "anything");
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [PostgresFact]
    public async Task CookieAuthenticatedRequestsAreRejectedWithoutTheCustomSessionHeaderOrFromAnUntrustedOrigin()
    {
        // The refresh cookie is Secure/HttpOnly and scoped to /api/v1/auth, so it can never be read or forged by
        // JS on another site - but a browser still attaches it automatically to any cross-site request it makes.
        // The X-NeuroLearn-Session custom-header requirement is the actual CSRF defense: setting a custom header
        // forces a CORS preflight, which the server's strict origin allowlist then fails for anything not
        // explicitly configured. This test exercises the server-side half of that contract directly - a request
        // that lacks the header, or carries an Origin outside the allowlist, must never reach account state.
        // Cors:Origins is read eagerly from builder.Configuration before the host is built (same reason
        // TrustedProxyHeaderPartitionsRateLimitsByForwardedClientIpNotTheProxyItself below sets its override via
        // an environment variable rather than Factory()'s in-memory config overlay).
        Environment.SetEnvironmentVariable("Cors__Origins__0", "https://neurolearn.example.test");
        try
        {
            await using var factory = await Factory();
            using var client = Client(factory);

            using var noHeader = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
            { Content = JsonContent.Create(new { email = Email(), password = Password }) };
            using var noHeaderResponse = await client.SendAsync(noHeader);
            Assert.Equal(HttpStatusCode.Forbidden, noHeaderResponse.StatusCode);

            using var untrustedOrigin = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
            { Content = JsonContent.Create(new { email = Email(), password = Password }) };
            untrustedOrigin.Headers.Add("X-NeuroLearn-Session", "1");
            untrustedOrigin.Headers.Add("Origin", "https://attacker.example.test");
            using var untrustedResponse = await client.SendAsync(untrustedOrigin);
            Assert.Equal(HttpStatusCode.Forbidden, untrustedResponse.StatusCode);

            // The configured production origin, with the header present, reaches real auth logic (invalid
            // credentials for a never-registered address, not blocked at the origin gate).
            using var trustedOrigin = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
            { Content = JsonContent.Create(new { email = Email(), password = Password }) };
            trustedOrigin.Headers.Add("X-NeuroLearn-Session", "1");
            trustedOrigin.Headers.Add("Origin", "https://neurolearn.example.test");
            using var trustedResponse = await client.SendAsync(trustedOrigin);
            Assert.Equal(HttpStatusCode.Unauthorized, trustedResponse.StatusCode);
        }
        finally
        {
            Environment.SetEnvironmentVariable("Cors__Origins__0", null);
        }
    }

    // A JWT-tampering/forgery test was also added concurrently in PostgresTests.cs
    // (TamperedExpiredAndMalformedAccessTokensAreAllRejected) covering forged signature, expiry and malformed
    // shape together - that one supersedes an earlier, narrower draft of the same scenario that lived here.

    private static string Email() => $"{Guid.NewGuid():N}@example.test";
    private static string Code(string text) => Regex.Match(text, @"(?<!\d)(\d{6})(?!\d)").Groups[1].Value;

    private static string ResetToken(EmailMessage message)
    {
        var link = Regex.Match(message.Text, @"https://\S+/auth/reset\S*").Value;
        Assert.StartsWith("https://app.example.test/auth/reset#", link);
        return Uri.UnescapeDataString(link.Split('&').Single(part => part.StartsWith("token="))["token=".Length..]);
    }

    private static async Task<WebApplicationFactory<Program>> Factory(
        Dictionary<string, string?>? configuration = null, IEmailSender? mail = null, IGoogleIdentityValidator? google = null,
        TimeProvider? clock = null, TimeSpan? resetTokenLifetime = null)
    {
        var connection = Environment.GetEnvironmentVariable("NEUROLEARN_TEST_POSTGRES")!;
        if (!(new NpgsqlConnectionStringBuilder(connection).Database?.EndsWith("_test", StringComparison.Ordinal) ?? false))
            throw new InvalidOperationException("Refusing integration writes to a database not ending in _test.");
        Environment.SetEnvironmentVariable("ConnectionStrings__Main", connection);
        Environment.SetEnvironmentVariable("Jwt__SigningKey", SigningKey);
        Environment.SetEnvironmentVariable("Files__Root", Files);
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            if (configuration is not null)
                builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(configuration));
            builder.ConfigureServices(services =>
            {
                if (mail is not null) services.AddSingleton(mail);
                if (google is not null) services.AddSingleton(google);
                if (clock is not null) services.AddSingleton(clock);
                if (resetTokenLifetime is { } lifetime)
                    services.PostConfigure<DataProtectionTokenProviderOptions>(options => options.TokenLifespan = lifetime);
            });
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

    private static async Task<(HttpStatusCode Status, JsonElement Body)> Send(HttpClient client, string method, string path, object? body = null, string? cookie = null)
    {
        using var message = Message(method, path, body, cookie);
        using var response = await client.SendAsync(message);
        var content = await response.Content.ReadAsStringAsync();
        if (content.Length == 0) return (response.StatusCode, default);
        using var json = JsonDocument.Parse(content);
        return (response.StatusCode, json.RootElement.Clone());
    }

    private static async Task AssertStatus(Task<HttpResponseMessage> request, HttpStatusCode expected)
    {
        using var response = await request;
        Assert.Equal(expected, response.StatusCode);
    }

    private sealed class CapturingEmailSender(Func<CancellationToken, Task>? beforeSend = null) : IEmailSender
    {
        private readonly ConcurrentQueue<EmailMessage> messages = new();
        private readonly TaskCompletionSource firstMessage = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool IsConfigured => true;
        public IReadOnlyList<EmailMessage> Messages => messages.ToArray();
        public Task WaitForMessage() => firstMessage.Task.WaitAsync(TimeSpan.FromSeconds(5));
        public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
        {
            if (beforeSend is not null) await beforeSend(cancellationToken);
            messages.Enqueue(message);
            firstMessage.TrySetResult();
        }
    }

    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan time) => now += time;
    }

    private sealed class EmailClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class ResendHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }

    private sealed class ScriptedGoogleValidator : IGoogleIdentityValidator
    {
        public bool IsConfigured => true;
        public Dictionary<string, GoogleIdentity> Identities { get; } = [];
        public Task<GoogleIdentity> ValidateAsync(string credential, CancellationToken cancellationToken) =>
            Identities.TryGetValue(credential, out var identity)
                ? Task.FromResult(identity)
                : throw new InvalidOperationException("Unknown test credential.");
    }
}
