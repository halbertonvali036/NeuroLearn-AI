using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NeuroLearn.Application;
using NeuroLearn.Infrastructure;
using Xunit;

namespace NeuroLearn.Tests;

/// <summary>
/// Transport-level coverage for the HTTPS email providers. These tests script the OAuth and API endpoints, so
/// they prove request shape, token reuse/refresh, MIME construction and failure reporting without sending mail
/// or requiring live Google/Brevo credentials.
/// </summary>
public sealed class EmailProviderTests
{
    private const string Sender = "neurolearn.sender@example.test";

    [Fact]
    public async Task GmailRefreshesAnAccessTokenSendsLocalizedMimeAndReusesTheToken()
    {
        var handler = new ScriptedHandler(Token("access-1"), Ok(), Ok());
        var sender = Delivery(Gmail(), handler);
        var message = AuthEmailTemplates.Verification("student@example.test", "001234", "az", 10);

        await sender.SendAsync(message, CancellationToken.None);
        await sender.SendAsync(message, CancellationToken.None);

        Assert.Equal(3, handler.Requests.Count);
        var token = handler.Requests[0];
        Assert.Equal("https://oauth2.googleapis.com/token", token.Uri.AbsoluteUri);
        Assert.Equal(HttpMethod.Post, token.Method);
        Assert.Equal("application/x-www-form-urlencoded", token.ContentType);
        var form = Form(token.Body!);
        Assert.Equal("client-id.apps.googleusercontent.com", form["client_id"]);
        Assert.Equal("client-secret", form["client_secret"]);
        Assert.Equal("refresh-token-value-123456", form["refresh_token"]);
        Assert.Equal("refresh_token", form["grant_type"]);

        var send = handler.Requests[1];
        Assert.Equal("https://gmail.googleapis.com/gmail/v1/users/me/messages/send", send.Uri.AbsoluteUri);
        Assert.Equal("Bearer access-1", send.Authorization);
        Assert.StartsWith("application/json", send.ContentType);
        using var json = JsonDocument.Parse(send.Body!);
        var raw = json.RootElement.GetProperty("raw").GetString();
        Assert.NotNull(raw);
        var mime = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(raw));
        Assert.Contains("From: \"NeuroLearn AI\" <neurolearn.sender@example.test>", mime);
        Assert.Contains("To: student@example.test", mime);
        Assert.Contains("MIME-Version: 1.0", mime);
        Assert.Contains("multipart/alternative", mime);
        Assert.Contains("Content-Type: text/plain; charset=\"UTF-8\"", mime);
        Assert.Contains("Content-Type: text/html; charset=\"UTF-8\"", mime);
        var html = System.Net.WebUtility.HtmlDecode(DecodePart(mime, "text/html"));
        var plain = DecodePart(mime, "text/plain");
        Assert.Contains("E-poçt ünvanınızı təsdiqləyin", html);
        Assert.Contains("001234", html);
        Assert.Contains("001234", plain);

        // The cached access token is reused for the second message.
        Assert.Equal(3, handler.Requests.Count);
        Assert.Equal("Bearer access-1", handler.Requests[2].Authorization);
    }

    [Fact]
    public async Task GmailRefreshesAgainAfterTheAccessTokenExpires()
    {
        var clock = new TestClock();
        var handler = new ScriptedHandler(Token("access-1"), Ok(), Token("access-2"), Ok());
        var sender = Delivery(Gmail(), handler, clock);

        await sender.SendAsync(Message(), CancellationToken.None);
        clock.Advance(TimeSpan.FromHours(2));
        await sender.SendAsync(Message(), CancellationToken.None);

        Assert.Equal(4, handler.Requests.Count);
        Assert.Equal("https://oauth2.googleapis.com/token", handler.Requests[2].Uri.AbsoluteUri);
        Assert.Equal("Bearer access-2", handler.Requests[3].Authorization);
    }

    [Fact]
    public async Task GmailRetriesOnceAfterUnauthorizedWithoutDuplicatingTheMessage()
    {
        var handler = new ScriptedHandler(
            Token("stale"), Status(HttpStatusCode.Unauthorized, """{"error":{"status":"UNAUTHENTICATED"}}"""),
            Token("fresh"), Ok());
        var sender = Delivery(Gmail(), handler);

        await sender.SendAsync(Message(), CancellationToken.None);

        Assert.Equal(4, handler.Requests.Count);
        Assert.Equal("Bearer stale", handler.Requests[1].Authorization);
        Assert.Equal("https://oauth2.googleapis.com/token", handler.Requests[2].Uri.AbsoluteUri);
        Assert.Equal("Bearer fresh", handler.Requests[3].Authorization);
    }

    [Fact]
    public async Task GmailRevokedRefreshTokenFailsWithoutSendingOrLeakingCredentials()
    {
        var handler = new ScriptedHandler(Status(HttpStatusCode.BadRequest, """{"error":"invalid_grant"}"""));
        var sender = Delivery(Gmail(), handler);

        var error = await Assert.ThrowsAsync<EmailDeliveryException>(() => sender.SendAsync(Message(), CancellationToken.None));

        Assert.Contains("no longer valid", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("refresh-token-value", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("client-secret", error.Message, StringComparison.Ordinal);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task GmailQuotaAndScopeFailuresAreReportedAsDeliveryFailures()
    {
        var handler = new ScriptedHandler(
            Token("access-1"),
            Status(HttpStatusCode.TooManyRequests, """{"error":{"code":429,"status":"RESOURCE_EXHAUSTED"}}"""));
        var sender = Delivery(Gmail(), handler);

        var error = await Assert.ThrowsAsync<EmailDeliveryException>(() => sender.SendAsync(Message(), CancellationToken.None));

        Assert.Equal("Email delivery failed (429).", error.Message);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task GmailEncodesHeaderLineBreaksInsteadOfEmittingAnInjectedHeader()
    {
        var handler = new ScriptedHandler(Token("access-1"), Ok());
        var sender = Delivery(Gmail(), handler);
        var unsafeMessage = new EmailMessage("student@example.test", "Hello\r\nBcc: victim@example.test", "<p>Hi</p>", "Hi");

        await sender.SendAsync(unsafeMessage, CancellationToken.None);

        using var json = JsonDocument.Parse(handler.Requests[1].Body!);
        var raw = json.RootElement.GetProperty("raw").GetString();
        Assert.NotNull(raw);
        var mime = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(raw));
        // The subject is RFC 2047 encoded, so the injected text never becomes its own header line.
        Assert.DoesNotContain("Bcc:", mime);
        Assert.DoesNotContain("Bcc:", DecodePart(mime, "text/html"));
        Assert.Single(mime.Split("\r\n").Where(line => line.StartsWith("Subject:", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task BrevoPostsTheTransactionalPayloadWithAHeaderKey()
    {
        var handler = new ScriptedHandler(Status(HttpStatusCode.Created, "{}"));
        var options = Brevo();
        var sender = Delivery(options, handler);
        var message = AuthEmailTemplates.PasswordReset("student@example.test",
            "https://app.example.test/auth/reset#email=student%40example.test&token=fixture", "tr");

        await sender.SendAsync(message, CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        Assert.Equal("https://api.brevo.com/v3/smtp/email", request.Uri.AbsoluteUri);
        Assert.Equal("xkeysib-test-key", request.ApiKey);
        Assert.DoesNotContain("xkeysib", request.Uri.AbsoluteUri, StringComparison.Ordinal);
        using var json = JsonDocument.Parse(request.Body!);
        Assert.Equal(Sender, json.RootElement.GetProperty("sender").GetProperty("email").GetString());
        Assert.Equal("NeuroLearn AI", json.RootElement.GetProperty("sender").GetProperty("name").GetString());
        Assert.Equal("student@example.test", json.RootElement.GetProperty("to")[0].GetProperty("email").GetString());
        Assert.Equal(message.Subject, json.RootElement.GetProperty("subject").GetString());
        Assert.Equal(message.Html, json.RootElement.GetProperty("htmlContent").GetString());
        Assert.Equal(message.Text, json.RootElement.GetProperty("textContent").GetString());
        Assert.Contains("Yeni şifre belirle", message.Html);
    }

    [Fact]
    public async Task BrevoRateLimitIsReportedAsDeliveryFailure()
    {
        var handler = new ScriptedHandler(Status(HttpStatusCode.TooManyRequests, """{"message":"rate limit"}"""));
        var sender = Delivery(Brevo(), handler);

        var error = await Assert.ThrowsAsync<EmailDeliveryException>(() => sender.SendAsync(Message(), CancellationToken.None));

        Assert.Equal("Email delivery failed (429).", error.Message);
    }

    [Fact]
    public void ProviderConfigurationRequiresItsOwnCredentialsAndAValidSender()
    {
        Assert.True(Gmail().IsConfigured);
        Assert.True(Brevo().IsConfigured);
        Assert.True(new EmailOptions
        {
            Provider = "resend", ResendApiKey = "re_test_key", FromAddress = Sender
        }.IsConfigured);

        Assert.False(new EmailOptions
        {
            Provider = "gmail", GmailClientId = "client-id", GmailClientSecret = "secret",
            FromAddress = Sender
        }.IsConfigured);
        Assert.False(new EmailOptions
        {
            Provider = "brevo", BrevoApiKey = "", FromAddress = Sender
        }.IsConfigured);
        Assert.False(new EmailOptions
        {
            Provider = "unknown", ResendApiKey = "re_test_key", FromAddress = Sender
        }.IsConfigured);
        Assert.False(new EmailOptions
        {
            Provider = "brevo", BrevoApiKey = "xkeysib-test-key", FromAddress = Sender,
            FromName = "NeuroLearn\r\nBcc: victim@example.test"
        }.IsConfigured);
    }

    private static EmailOptions Gmail() => new()
    {
        Provider = "gmail",
        GmailClientId = "client-id.apps.googleusercontent.com",
        GmailClientSecret = "client-secret",
        GmailRefreshToken = "refresh-token-value-123456",
        FromAddress = Sender,
        FromName = "NeuroLearn AI",
    };

    private static EmailOptions Brevo() => new()
    {
        Provider = "brevo",
        BrevoApiKey = "xkeysib-test-key",
        FromAddress = Sender,
        FromName = "NeuroLearn AI",
    };

    private static EmailDelivery Delivery(EmailOptions options, HttpMessageHandler handler, TimeProvider? clock = null) =>
        new(Options.Create(options), new ClientFactory(new HttpClient(handler)), NullLogger<EmailDelivery>.Instance,
            clock ?? TimeProvider.System);

    private static EmailMessage Message() =>
        new("student@example.test", "Your NeuroLearn verification code", "<p>Use 001234.</p>", "Use 001234.");

    private static Func<HttpRequestMessage, Task<HttpResponseMessage>> Token(string accessToken) =>
        _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent($$"""{"access_token":"{{accessToken}}","expires_in":3600}""",
                Encoding.UTF8, "application/json"),
        });

    private static Func<HttpRequestMessage, Task<HttpResponseMessage>> Ok() =>
        Status(HttpStatusCode.OK, """{"id":"message-id"}""");

    private static Func<HttpRequestMessage, Task<HttpResponseMessage>> Status(HttpStatusCode status, string body) =>
        _ => Task.FromResult(new HttpResponseMessage(status)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        });

    private static Dictionary<string, string> Form(string body) => body.Split('&').Select(pair =>
    {
        var parts = pair.Split('=', 2);
        return new KeyValuePair<string, string>(Decode(parts[0]), Decode(parts.Length > 1 ? parts[1] : ""));
    }).ToDictionary(pair => pair.Key, pair => pair.Value);

    private static string Decode(string value) => Uri.UnescapeDataString(value.Replace('+', ' '));

    private static string DecodePart(string mime, string contentType)
    {
        var marker = $"Content-Type: {contentType}; charset=\"UTF-8\"";
        var start = mime.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Missing {contentType} part.");
        var bodyStart = mime.IndexOf("\r\n\r\n", start, StringComparison.Ordinal) + 4;
        var end = mime.IndexOf("\r\n--", bodyStart, StringComparison.Ordinal);
        Assert.True(end > bodyStart, $"Missing boundary after {contentType}.");
        var encoded = mime[bodyStart..end].Replace("\r\n", "", StringComparison.Ordinal);
        return Encoding.UTF8.GetString(Convert.FromBase64String(encoded));
    }

    private sealed record Captured(HttpMethod Method, Uri Uri, string? Body, string? Authorization, string? ApiKey, string? ContentType);

    private sealed class ScriptedHandler(params Func<HttpRequestMessage, Task<HttpResponseMessage>>[] responses) : HttpMessageHandler
    {
        private readonly Queue<Func<HttpRequestMessage, Task<HttpResponseMessage>>> pending = new(responses);
        public List<Captured> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            var apiKey = request.Headers.TryGetValues("api-key", out var keys) ? keys.Single() : null;
            Requests.Add(new(request.Method, request.RequestUri!, body, request.Headers.Authorization?.ToString(), apiKey,
                request.Content?.Headers.ContentType?.ToString()));
            if (!pending.TryDequeue(out var response)) throw new InvalidOperationException("Unexpected email provider request.");
            return await response(request);
        }
    }

    private sealed class ClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan time) => now += time;
    }
}
