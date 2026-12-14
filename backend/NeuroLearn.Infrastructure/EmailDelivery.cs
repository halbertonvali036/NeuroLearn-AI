using System.Net;
using System.Net.Mail;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NeuroLearn.Application;

namespace NeuroLearn.Infrastructure;

/// <summary>
/// Configuration for transactional email. Two transports are supported: authenticated SMTP (works with
/// Brevo's and Gmail's free relays) and Resend's HTTPS API. Nothing is sent unless <see cref="IsConfigured"/>
/// is true, and the API never falls back to logging message content or pretending delivery succeeded.
/// </summary>
public sealed class EmailOptions
{
    /// <summary><c>smtp</c> or <c>resend</c>.</summary>
    public string Provider { get; set; } = "smtp";
    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public string? Username { get; set; }
    public string? Password { get; set; }
    public string? ResendApiKey { get; set; }
    public string? FromAddress { get; set; }
    public string? FromName { get; set; } = "NeuroLearn AI";
    /// <summary>Public HTTPS frontend origin used to build the one-time password-reset link, e.g.
    /// <c>https://neurolearn-ai-nine.vercel.app</c>. No trailing slash and no query string.</summary>
    public string? AppBaseUrl { get; set; }
    public int TimeoutSeconds { get; set; } = 15;

    public bool IsSmtp => string.Equals(Provider, "smtp", StringComparison.OrdinalIgnoreCase);
    public bool IsResend => string.Equals(Provider, "resend", StringComparison.OrdinalIgnoreCase);

    public bool IsConfigured => MailAddress.TryCreate(FromAddress, out var sender) && sender.Address == FromAddress &&
        (IsSmtp ? !string.IsNullOrWhiteSpace(Host) : IsResend &&
            ResendApiKey is { Length: > 3 } key && key.StartsWith("re_", StringComparison.Ordinal) && !key.Any(char.IsWhiteSpace));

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
}

/// <summary>Transport failure with no recipient, credential or message content in the text, so it is safe to log.</summary>
public sealed class EmailDeliveryException(string message, Exception? inner = null) : Exception(message, inner);

public sealed class EmailDelivery(
    IOptions<EmailOptions> options, IHttpClientFactory clients, ILogger<EmailDelivery> logger) : IEmailSender
{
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
            if (Config.IsResend) await SendWithResendAsync(message, timeout.Token);
            else await SendWithSmtpAsync(message, timeout.Token);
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
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", Config.ResendApiKey);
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
}
