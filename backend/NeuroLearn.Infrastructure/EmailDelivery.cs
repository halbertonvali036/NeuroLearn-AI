using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Mail;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NeuroLearn.Application;

namespace NeuroLearn.Infrastructure;

/// <summary>
/// Configuration for transactional email. Four transports are supported: authenticated SMTP, Resend's and
/// Brevo's HTTPS APIs, and Gmail's API with OAuth 2.0. HTTPS transports are required on hosts that block
/// outbound SMTP. Nothing is sent unless <see cref="IsConfigured"/> is true, and the API never falls back to
/// logging message content or pretending delivery succeeded.
/// </summary>
public sealed class EmailOptions
{
    /// <summary><c>smtp</c>, <c>resend</c>, <c>gmail</c> or <c>brevo</c>.</summary>
    public string Provider { get; set; } = "smtp";
    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public string? Username { get; set; }
    public string? Password { get; set; }
    public string? ResendApiKey { get; set; }
    /// <summary>OAuth client ID for the dedicated Gmail sender. Use a separate Google Cloud project from
    /// Google Sign-In so the Gmail scope never affects the sign-in consent screen.</summary>
    public string? GmailClientId { get; set; }
    public string? GmailClientSecret { get; set; }
    /// <summary>Long-lived offline refresh token for the dedicated Gmail sender. Store it only in the
    /// deployment's secret store; it is never written to the database or logs.</summary>
    public string? GmailRefreshToken { get; set; }
    /// <summary>Brevo transactional API key. Brevo's free plan sends up to 300 emails/day after an
    /// individual sender address is verified; no custom domain is required.</summary>
    public string? BrevoApiKey { get; set; }
    public string? FromAddress { get; set; }
    public string? FromName { get; set; } = "NeuroLearn AI";
    /// <summary>Public HTTPS frontend origin used to build the one-time password-reset link, e.g.
    /// <c>https://neurolearn-ai-nine.vercel.app</c>. No trailing slash and no query string.</summary>
    public string? AppBaseUrl { get; set; }
    public int TimeoutSeconds { get; set; } = 15;

    public bool IsSmtp => string.Equals(Provider, "smtp", StringComparison.OrdinalIgnoreCase);
    public bool IsResend => string.Equals(Provider, "resend", StringComparison.OrdinalIgnoreCase);
    public bool IsGmail => string.Equals(Provider, "gmail", StringComparison.OrdinalIgnoreCase);
    public bool IsBrevo => string.Equals(Provider, "brevo", StringComparison.OrdinalIgnoreCase);

    public bool IsConfigured => HasValidSender &&
        (IsSmtp ? !string.IsNullOrWhiteSpace(Host)
            : IsResend ? ResendApiKey is { Length: > 3 } key &&
                key.StartsWith("re_", StringComparison.Ordinal) && !key.Any(char.IsWhiteSpace)
            : IsGmail ? Valid(GmailClientId, 8) && Valid(GmailClientSecret, 8) && Valid(GmailRefreshToken, 20)
            : IsBrevo && Valid(BrevoApiKey, 8));

    public bool HasResetPage => TryResetPage(out _);

    public bool TryResetPage(out string page)
    {
        page = "";
        if (!Uri.TryCreate(AppBaseUrl, UriKind.Absolute, out var url) || url.Scheme != "https" ||
            !string.IsNullOrEmpty(url.Query) || !string.IsNullOrEmpty(url.Fragment) || !string.IsNullOrEmpty(url.UserInfo) ||
            url.AbsolutePath.TrimEnd('/').Length != 0) return false;
        page = url.GetLeftPart(UriPartial.Authority) + "/auth/reset";
        return true;
    }

    private bool HasValidSender => MailAddress.TryCreate(FromAddress, out var sender) &&
        sender.Address == FromAddress && !HasControlCharacters(FromAddress) && !HasControlCharacters(FromName);

    // Display names become MIME headers, so a line break here would allow header injection.
    private static bool HasControlCharacters(string? value) => value is not null && value.Any(c => c < ' ' || c == '\u007f');

    private static bool Valid(string? value, int minimum) =>
        value is not null && value.Length >= minimum && !value.Any(char.IsWhiteSpace);
}

/// <summary>Transport failure with no recipient, credential or message content in the text, so it is safe to log.</summary>
public sealed class EmailDeliveryException(string message, Exception? inner = null) : Exception(message, inner);

public sealed class EmailDelivery(
    IOptions<EmailOptions> options, IHttpClientFactory clients, ILogger<EmailDelivery> logger, TimeProvider clock) : IEmailSender
{
    private const string GmailTokenEndpoint = "https://oauth2.googleapis.com/token";
    private const string GmailSendEndpoint = "https://gmail.googleapis.com/gmail/v1/users/me/messages/send";
    private const string BrevoEndpoint = "https://api.brevo.com/v3/smtp/email";
    private readonly SemaphoreSlim gmailTokenLock = new(1, 1);
    private string? gmailAccessToken;
    private DateTimeOffset gmailAccessTokenExpires;

    private EmailOptions Config => options.Value;
    public bool IsConfigured => Config.IsConfigured;

    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        if (!IsConfigured) throw new EmailDeliveryException("Email delivery is not configured.");
        if (!MailAddress.TryCreate(message.To, out var recipient) || recipient.Address != message.To)
        {
            logger.LogWarning("Transactional email rejected an invalid recipient address.");
            throw new EmailDeliveryException("Email delivery failed.");
        }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(Config.TimeoutSeconds, 5, 60)));
        try
        {
            if (Config.IsSmtp) await SendWithSmtpAsync(message, timeout.Token);
            else if (Config.IsResend) await SendWithResendAsync(message, timeout.Token);
            else if (Config.IsGmail) await SendWithGmailAsync(message, timeout.Token);
            else if (Config.IsBrevo) await SendWithBrevoAsync(message, timeout.Token);
            else throw new EmailDeliveryException("Email provider is not configured.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Transactional email delivery timed out.");
            throw new EmailDeliveryException("Email delivery timed out.");
        }
        catch (EmailDeliveryException) { throw; }
        catch (SmtpException error)
        {
            logger.LogWarning("SMTP delivery failed ({Status}).", error.StatusCode);
            throw new EmailDeliveryException("Email delivery failed.", error);
        }
        catch (HttpRequestException error)
        {
            logger.LogWarning("Email API delivery failed ({Type}).", error.GetType().Name);
            throw new EmailDeliveryException("Email delivery failed.", error);
        }
    }

    private async Task SendWithSmtpAsync(EmailMessage message, CancellationToken ct)
    {
        using var mail = new MailMessage
        {
            From = new MailAddress(Config.FromAddress!, string.IsNullOrWhiteSpace(Config.FromName) ? null : Config.FromName),
            Subject = message.Subject,
            BodyEncoding = Encoding.UTF8,
            SubjectEncoding = Encoding.UTF8,
        };
        mail.To.Add(new MailAddress(message.To));
        mail.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(message.Text, Encoding.UTF8, "text/plain"));
        mail.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(message.Html, Encoding.UTF8, "text/html"));
        using var client = new SmtpClient(Config.Host!, Math.Clamp(Config.Port, 1, 65535))
        {
            EnableSsl = true, DeliveryMethod = SmtpDeliveryMethod.Network, UseDefaultCredentials = false,
        };
        if (!string.IsNullOrWhiteSpace(Config.Username))
            client.Credentials = new NetworkCredential(Config.Username, Config.Password);
        await client.SendMailAsync(mail, ct);
    }

    private async Task SendWithResendAsync(EmailMessage message, CancellationToken ct)
    {
        var http = clients.CreateClient("email");
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.resend.com/emails");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Config.ResendApiKey);
        var from = string.IsNullOrWhiteSpace(Config.FromName) ? Config.FromAddress! : $"{Config.FromName} <{Config.FromAddress}>";
        request.Content = new StringContent(JsonSerializer.Serialize(new
        {
            from, to = new[] { message.To }, subject = message.Subject, html = message.Html, text = message.Text
        }), Encoding.UTF8, "application/json");
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
        {
            logger.LogWarning("Resend API rejected a message ({Status}).", (int)response.StatusCode);
            throw new EmailDeliveryException($"Email delivery failed ({(int)response.StatusCode}).");
        }
    }

    private async Task SendWithBrevoAsync(EmailMessage message, CancellationToken ct)
    {
        var http = clients.CreateClient("email");
        using var request = new HttpRequestMessage(HttpMethod.Post, BrevoEndpoint);
        // The API key travels in a header, never a query string, and is redacted from HTTP logs in Program.cs.
        request.Headers.TryAddWithoutValidation("api-key", Config.BrevoApiKey!);
        var sender = new Dictionary<string, object?> { ["email"] = Config.FromAddress };
        if (!string.IsNullOrWhiteSpace(Config.FromName)) sender["name"] = Config.FromName;
        request.Content = new StringContent(JsonSerializer.Serialize(new
        {
            sender,
            to = new[] { new Dictionary<string, object?> { ["email"] = message.To } },
            subject = message.Subject,
            htmlContent = message.Html,
            textContent = message.Text
        }), Encoding.UTF8, "application/json");
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
        {
            var error = await ErrorCodeAsync(response, ct);
            logger.LogWarning("Brevo API rejected a message ({Status}, {Error}).", (int)response.StatusCode, error);
            throw new EmailDeliveryException($"Email delivery failed ({(int)response.StatusCode}).");
        }
    }

    private async Task SendWithGmailAsync(EmailMessage message, CancellationToken ct)
    {
        var raw = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(
            GmailMime.Build(message, Config.FromAddress!, Config.FromName, clock.GetUtcNow())));
        var token = await GmailTokenAsync(ct);
        using (var first = await GmailSendAsync(token, raw, ct))
        {
            if (first.StatusCode != HttpStatusCode.Unauthorized)
            {
                await EnsureGmailSuccessAsync(first, ct);
                return;
            }
        }
        // Google invalidates an access token after about an hour. A 401 means the request was not accepted,
        // so one forced refresh and retry is safe; other failures are never retried to avoid duplicate mail.
        InvalidateGmailToken();
        token = await GmailTokenAsync(ct);
        using var second = await GmailSendAsync(token, raw, ct);
        await EnsureGmailSuccessAsync(second, ct);
    }

    private async Task<HttpResponseMessage> GmailSendAsync(string token, string raw, CancellationToken ct)
    {
        var http = clients.CreateClient("email");
        using var request = new HttpRequestMessage(HttpMethod.Post, GmailSendEndpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = new StringContent(JsonSerializer.Serialize(new { raw }), Encoding.UTF8, "application/json");
        return await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
    }

    private async Task EnsureGmailSuccessAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return;
        var error = await ErrorCodeAsync(response, ct);
        logger.LogWarning("Gmail API rejected a message ({Status}, {Error}).", (int)response.StatusCode, error);
        throw new EmailDeliveryException($"Email delivery failed ({(int)response.StatusCode}).");
    }

    private async Task<string> GmailTokenAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (gmailAccessToken is { Length: > 0 } cached && gmailAccessTokenExpires > now.AddMinutes(1)) return cached;
        await gmailTokenLock.WaitAsync(ct);
        try
        {
            now = clock.GetUtcNow();
            if (gmailAccessToken is { Length: > 0 } current && gmailAccessTokenExpires > now.AddMinutes(1)) return current;
            var http = clients.CreateClient("email");
            using var request = new HttpRequestMessage(HttpMethod.Post, GmailTokenEndpoint);
            request.Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = Config.GmailClientId!,
                ["client_secret"] = Config.GmailClientSecret!,
                ["refresh_token"] = Config.GmailRefreshToken!,
                ["grant_type"] = "refresh_token",
            });
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode)
            {
                var error = await ErrorCodeAsync(response, ct);
                logger.LogWarning("Gmail token refresh failed ({Status}, {Error}).", (int)response.StatusCode, error);
                throw new EmailDeliveryException(error == "invalid_grant"
                    ? "Gmail authorization is no longer valid. Re-authorize the sender account."
                    : "Gmail access token could not be refreshed.");
            }
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var token = body.RootElement.TryGetProperty("access_token", out var access) ? access.GetString() : null;
            if (string.IsNullOrWhiteSpace(token))
            {
                logger.LogWarning("Gmail token refresh returned no access token.");
                throw new EmailDeliveryException("Gmail access token could not be refreshed.");
            }
            var seconds = body.RootElement.TryGetProperty("expires_in", out var expires) &&
                expires.TryGetInt32(out var lifetime) ? lifetime : 3600;
            gmailAccessToken = token;
            gmailAccessTokenExpires = now.AddSeconds(Math.Clamp(seconds, 120, 3600) - 60);
            return token;
        }
        catch (JsonException)
        {
            logger.LogWarning("Gmail token refresh returned an unreadable response.");
            throw new EmailDeliveryException("Gmail access token could not be refreshed.");
        }
        finally
        {
            gmailTokenLock.Release();
        }
    }

    private void InvalidateGmailToken()
    {
        gmailAccessToken = null;
        gmailAccessTokenExpires = default;
    }

    /// <summary>Extracts only a short provider error code. Response bodies can contain recipient details, so they
    /// are never logged or surfaced.</summary>
    private static async Task<string> ErrorCodeAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var root = document.RootElement;
            if (!root.TryGetProperty("error", out var error)) return "";
            if (error.ValueKind == JsonValueKind.String)
                return error.GetString() is { Length: <= 64 } text ? text : "";
            if (error.TryGetProperty("status", out var status) && status.ValueKind == JsonValueKind.String)
                return status.GetString() is { Length: <= 64 } value ? value : "";
            if (error.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array &&
                errors.GetArrayLength() > 0 && errors[0].TryGetProperty("reason", out var reason) &&
                reason.ValueKind == JsonValueKind.String)
                return reason.GetString() is { Length: <= 64 } value ? value : "";
            return "";
        }
        catch (JsonException) { return ""; }
    }
}

/// <summary>Builds the RFC 5322 multipart/alternative message Gmail's <c>messages.send</c> expects. Bodies are
/// UTF-8 and base64 encoded, so Azerbaijani and Turkish copy is preserved without quoted-printable ambiguity.</summary>
internal static class GmailMime
{
    public static string Build(EmailMessage message, string fromAddress, string? fromName, DateTimeOffset now)
    {
        var boundary = "----=_NeuroLearn_" + Guid.NewGuid().ToString("N");
        var text = new StringBuilder();
        Header(text, "From", FormatAddress(fromAddress, fromName));
        Header(text, "To", message.To);
        Header(text, "Subject", EncodeWord(message.Subject));
        Header(text, "Date", now.ToString("r", CultureInfo.InvariantCulture));
        Header(text, "Message-ID", $"<{Guid.NewGuid():N}@{Domain(fromAddress)}>");
        Header(text, "MIME-Version", "1.0");
        Header(text, "Content-Type", $"multipart/alternative; boundary=\"{boundary}\"");
        text.Append("\r\n");
        Part(text, boundary, "text/plain", message.Text);
        Part(text, boundary, "text/html", message.Html);
        text.Append("--").Append(boundary).Append("--\r\n");
        return text.ToString();
    }

    private static void Header(StringBuilder text, string name, string value)
    {
        if (value.Any(c => c is '\r' or '\n'))
            throw new EmailDeliveryException("Email header contains an invalid line break.");
        text.Append(name).Append(": ").Append(value).Append("\r\n");
    }

    private static void Part(StringBuilder text, string boundary, string contentType, string body)
    {
        text.Append("--").Append(boundary).Append("\r\n");
        text.Append("Content-Type: ").Append(contentType).Append("; charset=\"UTF-8\"\r\n");
        text.Append("Content-Transfer-Encoding: base64\r\n\r\n");
        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(body));
        for (var offset = 0; offset < encoded.Length; offset += 76)
            text.Append(encoded, offset, Math.Min(76, encoded.Length - offset)).Append("\r\n");
        text.Append("\r\n");
    }

    private static string FormatAddress(string address, string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return address;
        var display = name.Trim();
        if (display.Any(c => c < ' ' || c == '\u007f'))
            throw new EmailDeliveryException("Email sender name contains an invalid control character.");
        if (display.Any(c => c > '\u007f')) return $"{EncodeWord(display)} <{address}>";
        return $"\"{display.Replace("\\", "\\\\").Replace("\"", "\\\"")}\" <{address}>";
    }

    private static string EncodeWord(string value) =>
        $"=?UTF-8?B?{Convert.ToBase64String(Encoding.UTF8.GetBytes(value))}?=";

    private static string Domain(string address)
    {
        var at = address.LastIndexOf('@');
        return at >= 0 && at < address.Length - 1 ? address[(at + 1)..] : "neurolearn.local";
    }
}
