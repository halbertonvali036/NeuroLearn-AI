using System.Net;
using NeuroLearn.Application;

namespace NeuroLearn.Infrastructure;

/// <summary>
/// Localized (English, Spanish, Turkish) transactional email templates that mirror the product's premium
/// purple identity. Everything is inline-styled and image-free so it renders consistently in Gmail, Outlook and
/// mobile clients without loading remote resources (which many clients block).
/// </summary>
public static class AuthEmailTemplates
{
    private sealed record Copy(
        string VerifySubject, string VerifyHeading, string VerifyIntro, string VerifyExpiry, string VerifyIgnore,
        string ResetSubject, string ResetHeading, string ResetIntro, string ResetButton, string ResetExpiry,
        string ResetRevoked, string ResetIgnore, string Footer);

    private static readonly Dictionary<string, Copy> Copies = new(StringComparer.OrdinalIgnoreCase)
    {
        ["en"] = new(
            "Your NeuroLearn verification code",
            "Verify your email",
            "Use this six-digit code to finish creating your NeuroLearn AI account.",
            "This code expires in {0} min. If you requested a new code, use the most recent one.",
            "If you didn't request this, you can safely ignore this email.",
            "Reset your NeuroLearn password",
            "Reset your password",
            "We received a request to reset the password for your NeuroLearn AI account.",
            "Choose a new password",
            "This link expires in 30 minutes and can only be used once.",
            "After the reset, every existing session is signed out.",
            "If you didn't request a reset, you can safely ignore this email.",
            "You received this email because this address was used for a NeuroLearn AI account."),
        ["es"] = new(
            "Tu código de verificación de NeuroLearn",
            "Verifica tu correo electrónico",
            "Usa este código de seis dígitos para terminar de crear tu cuenta de NeuroLearn AI.",
            "Este código caduca en {0} min. Si solicitaste un código nuevo, usa el más reciente.",
            "Si no lo solicitaste, puedes ignorar este correo.",
            "Restablece tu contraseña de NeuroLearn",
            "Restablece tu contraseña",
            "Recibimos una solicitud para restablecer la contraseña de tu cuenta de NeuroLearn AI.",
            "Elige una nueva contraseña",
            "Este enlace caduca en 30 minutos y solo puede usarse una vez.",
            "Después del restablecimiento, se cerrarán todas las sesiones activas.",
            "Si no solicitaste el restablecimiento, puedes ignorar este correo.",
            "Recibiste este correo porque esta dirección se usó para una cuenta de NeuroLearn AI."),
        ["tr"] = new(
            "NeuroLearn doğrulama kodunuz",
            "E-posta adresinizi doğrulayın",
            "NeuroLearn AI hesabınızı tamamlamak için bu altı haneli kodu girin.",
            "Bu kodun geçerlilik süresi {0} dakikadır. Yeni kod istediyseniz en son gönderilen kodu kullanın.",
            "Bu isteği siz yapmadıysanız bu e-postayı yok sayabilirsiniz.",
            "NeuroLearn şifrenizi sıfırlayın",
            "Şifrenizi sıfırlayın",
            "NeuroLearn AI hesabınızın şifresini sıfırlama isteği aldık.",
            "Yeni şifre belirle",
            "Bu bağlantı 30 dakika geçerlidir ve yalnızca bir kez kullanılabilir.",
            "Sıfırlamadan sonra tüm mevcut oturumlar kapatılır.",
            "Sıfırlama isteğinde bulunmadıysanız bu e-postayı yok sayabilirsiniz.",
            "Bu e-posta, bu adresle bir NeuroLearn AI hesabı oluşturulduğu için gönderildi.")
    };

    private static string Language(string? requested)
    {
        var locale = requested?.ToLowerInvariant();
        return locale is "es" or "tr" ? locale : "en";
    }

    public static EmailMessage Verification(string email, string code, string? language, int lifetimeMinutes)
    {
        var locale = Language(language);
        var copy = Copies[locale];
        var safeCode = WebUtility.HtmlEncode(code);
        var expiry = string.Format(System.Globalization.CultureInfo.InvariantCulture, copy.VerifyExpiry, lifetimeMinutes);
        var body = $"""
            <p style="margin:0 0 18px;color:#332a4d;font-size:16px;line-height:24px">{Html(copy.VerifyIntro)}</p>
            <div style="margin:0 0 18px;padding:22px 16px;background:#f4f0fd;border:1px solid #e2d7fb;border-radius:14px;text-align:center">
              <div style="font-family:'SFMono-Regular',Consolas,'Liberation Mono',monospace;font-size:34px;letter-spacing:10px;font-weight:700;color:#3b1d6e">{safeCode}</div>
            </div>
            <p style="margin:0 0 8px;color:#5c5375;font-size:14px;line-height:22px">{Html(expiry)}</p>
            <p style="margin:0;color:#8a82a0;font-size:13px;line-height:21px">{Html(copy.VerifyIgnore)}</p>
            """;
        return new(email, copy.VerifySubject, Wrap(locale, copy.VerifyHeading, copy.VerifySubject, body, copy.Footer),
            Plain(copy.VerifyHeading, copy.VerifyIntro, $"    {code}", expiry, copy.VerifyIgnore, copy.Footer));
    }

    public static EmailMessage PasswordReset(string email, string link, string? language)
    {
        var locale = Language(language);
        var copy = Copies[locale];
        var href = WebUtility.HtmlEncode(link);
        var body = $"""
            <p style="margin:0 0 22px;color:#332a4d;font-size:16px;line-height:24px">{Html(copy.ResetIntro)}</p>
            <p style="margin:0 0 26px"><a href="{href}" style="display:inline-block;padding:14px 26px;background:#6d3bd4;color:#ffffff;font-size:15px;font-weight:600;text-decoration:none;border-radius:12px">{Html(copy.ResetButton)}</a></p>
            <p style="margin:0 0 12px;color:#5c5375;font-size:14px;line-height:22px">{Html(copy.ResetExpiry)}</p>
            <p style="margin:0 0 12px;color:#5c5375;font-size:14px;line-height:22px">{Html(copy.ResetRevoked)}</p>
            <p style="margin:0 0 18px;color:#8a82a0;font-size:12px;line-height:20px;word-break:break-all">{href}</p>
            <p style="margin:0;color:#8a82a0;font-size:13px;line-height:21px">{Html(copy.ResetIgnore)}</p>
            """;
        return new(email, copy.ResetSubject, Wrap(locale, copy.ResetHeading, copy.ResetSubject, body, copy.Footer),
            Plain(copy.ResetHeading, copy.ResetIntro, "", copy.ResetButton + ": " + link, copy.ResetExpiry, copy.ResetRevoked,
                copy.ResetIgnore, copy.Footer));
    }

    private static string Wrap(string language, string heading, string title, string body, string footer) => $"""
        <!doctype html>
        <html lang="{Html(language)}"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
        <title>{Html(title)}</title></head>
        <body style="margin:0;padding:0;background:#f4f1fb;font-family:Arial,Helvetica,sans-serif">
        <div style="display:none;max-height:0;overflow:hidden;mso-hide:all">{Html(title)}</div>
        <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="background:#f4f1fb">
        <tr><td align="center" style="padding:36px 16px">
        <table role="presentation" width="560" cellpadding="0" cellspacing="0" style="width:100%;max-width:560px;background:#ffffff;border:1px solid #e6ddf7;border-radius:18px;overflow:hidden;font-family:Arial,Helvetica,sans-serif">
        <tr><td style="background-color:#5b2fae;background-image:linear-gradient(135deg,#2f1557 0%,#5b2fae 55%,#7b4ae0 100%);padding:26px 30px">
          <div style="color:#ffffff;font-size:20px;font-weight:700;letter-spacing:.3px">NeuroLearn AI</div>
        </td></tr>
        <tr><td style="padding:30px 30px 8px">
          <h1 style="margin:0 0 16px;color:#2b1b4d;font-size:22px;line-height:30px;font-weight:700">{Html(heading)}</h1>
          {body}
        </td></tr>
        <tr><td style="padding:18px 30px 26px;border-top:1px solid #efe9fb;color:#8a82a0;font-size:12px;line-height:19px">
          {Html(footer)}<br><span style="color:#6d3bd4;font-weight:600">NeuroLearn AI</span>
        </td></tr>
        </table></td></tr></table></body></html>
        """;

    private static string Plain(params string[] lines) => string.Join("\n\n", lines.Where(line => !string.IsNullOrWhiteSpace(line)));

    private static string Html(string value) => WebUtility.HtmlEncode(value);
}
