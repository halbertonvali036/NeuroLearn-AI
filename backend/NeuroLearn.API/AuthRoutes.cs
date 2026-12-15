using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using NeuroLearn.Application;
using NeuroLearn.Infrastructure;

namespace NeuroLearn.API;

public sealed record SessionCookies(bool Secure, SameSiteMode SameSite, IReadOnlySet<string> AllowedOrigins)
{
    public string Name => Secure ? "__Secure-neurolearn-refresh" : "neurolearn-refresh-dev";
    public CookieOptions Options(DateTimeOffset? expires = null) => new()
    {
        HttpOnly = true, Secure = Secure, SameSite = SameSite, Path = "/api/v1/auth", Expires = expires, IsEssential = true
    };
}

public record DeleteAccountInput([Required, StringLength(128)] string Password);

public static class AuthRoutes
{
    public static void MapAuth(this WebApplication app)
    {
        var group = app.MapGroup("/api/v1/auth").WithTags("Authentication").RequireRateLimiting("auth");
        group.MapGet("/config", (IGoogleIdentityValidator google, IEmailSender email, IOptions<AuthOptions> auth) =>
            new AuthConfigDto(google.IsConfigured, !auth.Value.RequireEmailVerification || email.IsConfigured, email.IsConfigured));
        var posting = group.MapGroup("").AddEndpointFilter(async (context, next) =>
        {
            var request = context.HttpContext.Request;
            var config = context.HttpContext.RequestServices.GetRequiredService<SessionCookies>();
            var origin = request.Headers.Origin.ToString();
            var ownOrigin = $"{request.Scheme}://{request.Host}";
            if (request.Headers["X-NeuroLearn-Session"] != "1" || (origin.Length > 0 &&
                !config.AllowedOrigins.Contains(origin) && !string.Equals(origin, ownOrigin, StringComparison.OrdinalIgnoreCase)))
                return Results.Problem(statusCode: 403, title: "Invalid session request origin");
            return await next(context);
        });
        posting.MapPost("/register", async (RegisterRequest input, Sessions service, HttpContext http, SessionCookies settings, CancellationToken ct) =>
        {
            var result = await service.Register(input, ct);
            return result.Session is null
                ? Results.Accepted(value: new VerificationPendingDto(true, result.Email, service.ResendCooldownSeconds))
                : Send(http, settings, result.Session, StatusCodes.Status201Created);
        }).RequireRateLimiting("authEmail");
        posting.MapPost("/login", async (LoginRequest input, Sessions service, HttpContext http, SessionCookies settings, CancellationToken ct) =>
            Send(http, settings, await service.Login(input, ct)));
        posting.MapPost("/verify-email", async (VerifyEmailRequest input, Sessions service, HttpContext http, SessionCookies settings, CancellationToken ct) =>
            Send(http, settings, await service.VerifyEmail(input, ct))).RequireRateLimiting("verification");
        posting.MapPost("/resend-verification", async (ForgotRequest input, Sessions service, CancellationToken ct) =>
        {
            await service.ResendVerification(input.Email, ct);
            return Results.Accepted(value: new
            {
                message = "If the account needs verification, check your email for a code.",
                resendCooldownSeconds = service.ResendCooldownSeconds
            });
        }).RequireRateLimiting("authEmail");
        posting.MapPost("/google", async (GoogleSignInRequest input, Sessions service, HttpContext http, SessionCookies settings, CancellationToken ct) =>
            Send(http, settings, await service.GoogleSignIn(input.Credential, ct))).RequireRateLimiting("verification");
        posting.MapPost("/refresh", async (Sessions service, HttpContext http, SessionCookies settings, CancellationToken ct) =>
        {
            try { return Send(http, settings, await service.Refresh(http.Request.Cookies[settings.Name], ct)); }
            catch (RequestProblem problem) when (problem.Status == 401)
            {
                http.Response.Cookies.Delete(settings.Name, settings.Options());
                throw;
            }
        });
        posting.MapPost("/logout", async (Sessions service, HttpContext http, SessionCookies settings, CancellationToken ct) =>
        {
            await service.Logout(http.User.Owner(), http.User.Family(), ct);
            return Remove(http, settings);
        }).RequireAuthorization();
        posting.MapPost("/logout-all", async (Sessions service, HttpContext http, SessionCookies settings, CancellationToken ct) =>
        {
            await service.Logout(http.User.Owner(), null, ct);
            return Remove(http, settings);
        }).RequireAuthorization();
        posting.MapPost("/change-password", async (ChangePasswordRequest input, Sessions service, HttpContext http, SessionCookies settings, CancellationToken ct) =>
        {
            await service.ChangePassword(http.User.Owner(), input, ct);
            return Remove(http, settings);
        }).RequireAuthorization();
        posting.MapGet("/sessions", async (HttpContext http, Sessions service, CancellationToken ct) =>
            new SessionsSummaryDto(await service.ActiveSessionCount(http.User.Owner(), ct))).RequireAuthorization();
        posting.MapPost("/sessions/revoke-others", async (HttpContext http, Sessions service, CancellationToken ct) =>
        {
            await service.RevokeOtherSessions(http.User.Owner(), http.User.Family(), ct);
            return new SessionsSummaryDto(await service.ActiveSessionCount(http.User.Owner(), ct));
        }).RequireAuthorization();
        posting.MapPost("/forgot-password", (ForgotRequest input, PasswordRecovery recovery) =>
        {
            recovery.Request(input.Email);
            return Results.Accepted(value: new { message = "If the account is eligible, follow the password reset instructions." });
        }).RequireRateLimiting("authEmail");
        posting.MapPost("/reset-password", async (ResetRequest input, Sessions service, HttpContext http, SessionCookies settings, CancellationToken ct) =>
        {
            await service.Reset(input, ct);
            return Remove(http, settings);
        }).RequireRateLimiting("verification");
        group.MapGet("/me", async (HttpContext http, UserManager<User> users, Sessions service, CancellationToken ct) =>
        {
            var user = await users.FindByIdAsync(http.User.Owner().ToString()) ?? throw new RequestProblem(401, "Invalid session");
            return await service.Account(user, ct);
        }).RequireAuthorization();
        posting.MapDelete("/account", async ([Microsoft.AspNetCore.Mvc.FromBody] DeleteAccountInput input, Sessions service, HttpContext http, SessionCookies settings, CancellationToken ct) =>
        {
            await service.DeleteAccount(http.User.Owner(), input.Password, ct);
            return Remove(http, settings);
        }).RequireAuthorization();
    }

    private static IResult Send(HttpContext http, SessionCookies settings, IssuedSession session, int status = 200)
    {
        http.Response.Cookies.Append(settings.Name, session.Refresh, settings.Options(session.RefreshExpires));
        return Results.Json(session.Access, statusCode: status);
    }

    private static IResult Remove(HttpContext http, SessionCookies settings)
    {
        http.Response.Cookies.Delete(settings.Name, settings.Options());
        return Results.NoContent();
    }
}
