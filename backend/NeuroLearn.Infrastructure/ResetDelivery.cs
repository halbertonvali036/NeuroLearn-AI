using System.Net;
using System.Net.Mail;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NeuroLearn.Application;

namespace NeuroLearn.Infrastructure;

public sealed class ResetEmailOptions
{
    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public string? Username { get; set; }
    public string? Password { get; set; }
    public string? From { get; set; }
    public string? ResetPage { get; set; }
}

public sealed class ResetDelivery(IOptions<ResetEmailOptions> options, ILogger<ResetDelivery> logger) : IPasswordResetDelivery
{
    private ResetEmailOptions Config => options.Value;
    public bool IsConfigured => !string.IsNullOrWhiteSpace(Config.Host) && !string.IsNullOrWhiteSpace(Config.From) &&
        Uri.TryCreate(Config.ResetPage, UriKind.Absolute, out var page) && page.Scheme == "https" && string.IsNullOrEmpty(page.Query);

    public async Task SendAsync(string email, string token, CancellationToken cancellationToken)
    {
        // Keep credentials out of server and proxy URL query logs; the browser reads the fragment.
        var link = $"{Config.ResetPage}#email={Uri.EscapeDataString(email)}&token={Uri.EscapeDataString(token)}";
        using var message = new MailMessage(Config.From!, email, "Reset your NeuroLearn password", $"Use this one-time link to reset your password:\n{link}");
        using var client = new SmtpClient(Config.Host!, Config.Port) { EnableSsl = true };
        if (!string.IsNullOrWhiteSpace(Config.Username))
            client.Credentials = new NetworkCredential(Config.Username, Config.Password);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try { await client.SendMailAsync(message, timeout.Token); }
        catch (SmtpException error) { logger.LogWarning("Password reset delivery failed ({Status}).", error.StatusCode); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { logger.LogWarning("Password reset delivery timed out."); }
    }
}
