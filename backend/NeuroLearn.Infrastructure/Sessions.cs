using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NeuroLearn.Application;
using NeuroLearn.Domain;

namespace NeuroLearn.Infrastructure;

public record IssuedSession(TokenDto Access, string Refresh, DateTimeOffset RefreshExpires);

/// <summary>Outcome of a registration attempt: either a signed-in session (when verification is not required in
/// this environment) or a pending verification marker. Never both, and never a fabricated session.</summary>
public record RegisterResult(IssuedSession? Session, bool VerificationRequired, string Email);

public sealed class Sessions(LearningDb db, UserManager<User> users, SignInManager<User> signIn,
    IAccessTokenIssuer issuer, IEmailSender email, AuthCodes codes, IOptions<AuthOptions> auth,
    IGoogleIdentityValidator google, PlatformSettings platformSettings,
    TimeProvider clock, IPrivateFiles files)
{
    private static RequestProblem InvalidCredentials() => new(401, "Invalid credentials or session");
    private static RequestProblem InvalidCode() => new(400, "Invalid verification code",
        "The code is invalid or has expired.", "invalid_verification_code");
    private static RequestProblem InvalidReset() => RequestProblem.Invalid("Invalid or expired reset token.");
    private DateTimeOffset Now => clock.GetUtcNow();
    private bool VerificationRequired => auth.Value.RequireEmailVerification;
    public int ResendCooldownSeconds => codes.ResendCooldownSeconds;
    private const string GoogleProvider = "Google";

    public async Task<RegisterResult> Register(RegisterRequest input, CancellationToken ct)
    {
        if (!await platformSettings.RegistrationEnabledAsync(ct))
            throw new RequestProblem(403, "Registration is currently disabled");
        var name = input.Name.Trim();
        if (name.Length < 2) throw RequestProblem.Invalid("Display name must have at least two characters.");
        var address = input.Email.Trim();
        if (VerificationRequired && !email.IsConfigured)
            throw new RequestProblem(503, "Email verification is not configured");
        await using var transaction = await db.BeginLockedTransaction($"auth.email:{users.NormalizeEmail(address)}", ct);
        // Requires a confirmed mailbox before sign-in only where the policy says so; development and testing
        // keep the instant-login behaviour their browser suites rely on.
        var user = new User { Id = Guid.NewGuid(), UserName = address, Email = address, EmailConfirmed = !VerificationRequired };
        var creation = await users.CreateAsync(user, input.Password);
        if (VerificationRequired && !creation.Succeeded &&
            creation.Errors.All(error => error.Code is "DuplicateEmail" or "DuplicateUserName"))
            return new(null, true, address);
        Ensure(creation, registration: true);
        Ensure(await users.AddToRoleAsync(user, "Student"));
        db.Profiles.Add(new() { UserId = user.Id, Name = name });
        db.Preferences.Add(new() { UserId = user.Id, Language = input.Language ?? "en" });
        if (VerificationRequired)
        {
            var code = await codes.IssueVerificationAsync(user.Id, ct)
                ?? throw new RequestProblem(429, "Please wait before requesting another code");
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            await SendIfAvailable(AuthEmailTemplates.Verification(address, code, input.Language, codes.LifetimeMinutes), ct);
            return new(null, true, user.Email!);
        }
        var session = await NewSession(user, Guid.NewGuid(), Now.AddDays(30), "auth.registered", ct);
        await transaction.CommitAsync(ct);
        return new(session, false, user.Email!);
    }

    public async Task<IssuedSession> Login(LoginRequest input, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(input.Email.Trim());
        if (user is null)
        {
            // Identity's PBKDF cost makes the unknown-account path closer to a real password check.
            _ = DummyHash.Value.VerifyHashedPassword(new(), DummyHash.PasswordHash, input.Password);
            throw InvalidCredentials();
        }
        await using var transaction = await db.LockOwner(user.Id, ct);
        await db.Entry(user).ReloadAsync(ct);
        if (db.Entry(user).State == EntityState.Detached || user.DisabledAt.HasValue ||
            !(await signIn.CheckPasswordSignInAsync(user, input.Password, lockoutOnFailure: true)).Succeeded)
        {
            await transaction.CommitAsync(ct);
            throw InvalidCredentials();
        }
        if (VerificationRequired && !user.EmailConfirmed)
        {
            await transaction.CommitAsync(ct);
            throw new RequestProblem(403, "Email verification required",
                "Confirm your email address before signing in.", "email_verification_required");
        }
        var session = await NewSession(user, Guid.NewGuid(), Now.AddDays(30), "auth.login", ct);
        await transaction.CommitAsync(ct);
        return session;
    }

    /// <summary>Confirms a six-digit code and signs the account in on the same step.</summary>
    public async Task<IssuedSession> VerifyEmail(VerifyEmailRequest input, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(input.Email.Trim()) ?? throw InvalidCode();
        await using var transaction = await db.LockOwner(user.Id, ct);
        await db.Entry(user).ReloadAsync(ct);
        if (db.Entry(user).State == EntityState.Detached || user.DisabledAt.HasValue || user.EmailConfirmed)
            throw InvalidCode();
        if (!(await signIn.CheckPasswordSignInAsync(user, input.Password, lockoutOnFailure: true)).Succeeded)
        {
            await transaction.CommitAsync(ct);
            throw InvalidCode();
        }
        if (!await codes.VerifyAsync(user.Id, EmailCodePurpose.VerifyEmail, input.Code, ct))
        {
            // Persist the failed-attempt counter before reporting the same generic failure.
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            throw InvalidCode();
        }
        user.EmailConfirmed = true;
        Ensure(await users.UpdateAsync(user));
        var session = await NewSession(user, Guid.NewGuid(), Now.AddDays(30), "auth.emailVerified", ct);
        await transaction.CommitAsync(ct);
        return session;
    }

    /// <summary>Resends a verification code. Always reports success for an eligible-looking address so the endpoint
    /// cannot be used to enumerate accounts; the cooldown is enforced on the stored row.</summary>
    public async Task ResendVerification(string rawEmail, CancellationToken ct)
    {
        if (!VerificationRequired) return;
        if (!email.IsConfigured)
            throw new RequestProblem(503, "Email verification is not configured");
        var user = await users.FindByEmailAsync(rawEmail.Trim());
        if (user?.Email is null || user.DisabledAt.HasValue || user.EmailConfirmed) return;
        await using var transaction = await db.LockOwner(user.Id, ct);
        await db.Entry(user).ReloadAsync(ct);
        if (db.Entry(user).State == EntityState.Detached || user.Email is null || user.DisabledAt.HasValue || user.EmailConfirmed)
        {
            await transaction.CommitAsync(ct);
            return;
        }
        var code = await codes.IssueVerificationAsync(user.Id, ct);
        if (code is null)
        {
            await transaction.CommitAsync(ct);
            return;
        }
        await db.SaveChangesAsync(ct);
        var language = await Language(user.Id, ct);
        await transaction.CommitAsync(ct);
        await SendIfAvailable(AuthEmailTemplates.Verification(user.Email, code, language, codes.LifetimeMinutes), ct);
    }

    /// <summary>Signs in with a verified Google ID token, creating a Student account or safely linking an existing
    /// confirmed account. A Google identity is linked only when Google marked the email verified and the local
    /// account already confirmed that mailbox, which prevents pre-registration hijacking.</summary>
    public async Task<IssuedSession> GoogleSignIn(string credential, CancellationToken ct)
    {
        if (!google.IsConfigured) throw new RequestProblem(503, "Google sign-in is not configured");
        GoogleIdentity identity;
        try { identity = await google.ValidateAsync(credential, ct); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            throw new RequestProblem(401, "Google sign-in failed", null, "google_sign_in_failed");
        }
        if (!identity.EmailVerified)
            throw new RequestProblem(400, "Google email is not verified", null, "google_email_unverified");
        var email = identity.Email.Trim();
        await using var transaction = await db.BeginLockedTransaction($"auth.google:{identity.Subject}", ct);
        var linked = await users.FindByLoginAsync(GoogleProvider, identity.Subject);
        if (linked is not null)
        {
            await LockGoogleAccount(linked, ct);
            var session = await NewSession(linked, Guid.NewGuid(), Now.AddDays(30), "auth.googleLogin", ct);
            await transaction.CommitAsync(ct);
            return session;
        }
        if (!identity.EmailAuthoritative)
            throw new RequestProblem(400, "Google cannot verify current ownership of this email",
                "Use email and password for this address.", "google_email_not_authoritative");

        await db.LockTransaction($"auth.email:{users.NormalizeEmail(email)}", ct);
        var existing = await users.FindByEmailAsync(email);
        if (existing is not null)
        {
            await LockGoogleAccount(existing, ct);
            if (!existing.EmailConfirmed)
            {
                await transaction.CommitAsync(ct);
                throw new RequestProblem(409, "Confirm your email before linking Google",
                    "Verify this account's email address first, then try Google again.", "account_email_unverified");
            }
            if ((await users.GetLoginsAsync(existing)).Any(login => login.LoginProvider == GoogleProvider))
                throw new RequestProblem(409, "This Google account could not be linked");
            Ensure(await users.AddLoginAsync(existing, new UserLoginInfo(GoogleProvider, identity.Subject, GoogleProvider)));
            var session = await NewSession(existing, Guid.NewGuid(), Now.AddDays(30), "auth.googleLinked", ct);
            await transaction.CommitAsync(ct);
            return session;
        }

        if (!await platformSettings.RegistrationEnabledAsync(ct))
            throw new RequestProblem(403, "Registration is currently disabled");
        var user = new User
        {
            Id = Guid.NewGuid(), UserName = email, Email = email, EmailConfirmed = true,
            // Google already verified the address, so no separate verification code is needed.
        };
        Ensure(await users.CreateAsync(user), registration: true);
        Ensure(await users.AddToRoleAsync(user, "Student"));
        db.Profiles.Add(new() { UserId = user.Id, Name = DisplayName(identity, email) });
        db.Preferences.Add(new() { UserId = user.Id });
        Ensure(await users.AddLoginAsync(user, new UserLoginInfo(GoogleProvider, identity.Subject, GoogleProvider)));
        var newSession = await NewSession(user, Guid.NewGuid(), Now.AddDays(30), "auth.googleRegistered", ct);
        await transaction.CommitAsync(ct);
        return newSession;
    }

    public async Task<IssuedSession> Refresh(string? raw, CancellationToken ct)
    {
        if (raw is null || raw.Length != 43) throw InvalidCredentials();
        var hash = Hash(raw);
        var owner = await db.RefreshTokens.AsNoTracking().Where(t => t.Hash == hash).Select(t => (Guid?)t.OwnerId).SingleOrDefaultAsync(ct);
        if (owner is null) throw InvalidCredentials();
        await using var transaction = await db.LockOwner(owner.Value, ct);
        var token = await db.RefreshTokens.SingleOrDefaultAsync(t => t.Hash == hash, ct) ?? throw InvalidCredentials();
        var now = Now;
        if (token.ExpiresAt <= now) throw InvalidCredentials();
        if (token.RotatedAt.HasValue)
        {
            await Revoke(owner.Value, token.Family, ct);
            Audit(owner.Value, "auth.refreshReuse");
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            throw InvalidCredentials();
        }
        var user = await users.FindByIdAsync(owner.Value.ToString());
        if (token.RevokedAt.HasValue || user is null || user.DisabledAt.HasValue || await users.IsLockedOutAsync(user))
            throw InvalidCredentials();
        token.RotatedAt = now;
        token.RevokedAt = now;
        var session = await NewSession(user, token.Family, token.ExpiresAt, null, ct);
        await transaction.CommitAsync(ct);
        return session;
    }

    public async Task<AccountDto> Account(User user, CancellationToken ct)
    {
        var profile = await db.Profiles.AsNoTracking().Where(p => p.UserId == user.Id)
            .Select(p => new { p.Name, p.AvatarKey, p.Plan }).SingleAsync(ct);
        return new(user.Id, profile.Name, (await users.GetRolesAsync(user)).Order().ToArray(),
            profile.AvatarKey.HasValue, profile.AvatarKey?.ToString("N"), profile.Plan == PlanTier.Pro ? "pro" : "free");
    }

    /// <summary>Active, non-revoked, non-expired refresh-token families for this account. Device/browser detail
    /// isn't tracked on RefreshToken today, so this is a count, not a per-device list.</summary>
    public Task<int> ActiveSessionCount(Guid owner, CancellationToken ct) =>
        db.RefreshTokens.CountAsync(r => r.OwnerId == owner && r.RevokedAt == null && r.ExpiresAt > Now, ct);

    /// <summary>Revokes every session except the caller's own current one - "sign out everywhere else" without
    /// logging the caller out. Distinct from Logout(owner, null), which also ends the current session.</summary>
    public async Task<int> RevokeOtherSessions(Guid owner, Guid currentFamily, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(owner, ct);
        var count = await db.RefreshTokens
            .Where(r => r.OwnerId == owner && r.Family != currentFamily && r.RevokedAt == null)
            .ExecuteUpdateAsync(update => update.SetProperty(r => r.RevokedAt, Now), ct);
        if (count > 0) Audit(owner, "auth.revokeOtherSessions");
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return count;
    }

    public async Task Logout(Guid owner, Guid? family, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(owner, ct);
        await Revoke(owner, family, ct);
        Audit(owner, family.HasValue ? "auth.logout" : "auth.logoutAll");
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task ChangePassword(Guid owner, ChangePasswordRequest request, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(owner, ct);
        var user = await users.FindByIdAsync(owner.ToString()) ?? throw InvalidCredentials();
        Ensure(await users.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword));
        await Revoke(owner, null, ct);
        Audit(owner, "auth.passwordChanged");
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task SendPasswordReset(string rawEmail, string page, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(rawEmail.Trim());
        if (user is null) return;
        EmailMessage message;
        await using (var transaction = await db.LockOwner(user.Id, ct))
        {
            await db.Entry(user).ReloadAsync(ct);
            if (db.Entry(user).State == EntityState.Detached || user.Email is null || user.DisabledAt.HasValue ||
                !await users.HasPasswordAsync(user) || !await codes.ReservePasswordResetAsync(user.Id, ct))
                return;

            var token = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(await users.GeneratePasswordResetTokenAsync(user)));
            // Keep credentials out of proxy/access logs; the browser reads the fragment.
            var link = $"{page}#email={Uri.EscapeDataString(user.Email)}&token={Uri.EscapeDataString(token)}";
            message = AuthEmailTemplates.PasswordReset(user.Email, link, await Language(user.Id, ct));
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        await SendIfAvailable(message, ct);
    }

    public async Task Reset(ResetRequest input, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(input.Email.Trim()) ?? throw InvalidReset();
        await using var transaction = await db.LockOwner(user.Id, ct);
        await db.Entry(user).ReloadAsync(ct);
        if (db.Entry(user).State == EntityState.Detached || user.DisabledAt.HasValue || !await users.HasPasswordAsync(user))
            throw InvalidReset();
        string token;
        try { token = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(input.Token)); }
        catch (FormatException) { throw InvalidReset(); }
        if (!(await users.ResetPasswordAsync(user, token, input.Password)).Succeeded) throw InvalidReset();
        // Delivering to this mailbox proved ownership, so finish verification at the same time.
        if (!user.EmailConfirmed || user.LockoutEnd.HasValue || user.AccessFailedCount != 0)
        {
            user.EmailConfirmed = true;
            user.LockoutEnd = null;
            user.AccessFailedCount = 0;
            Ensure(await users.UpdateAsync(user));
        }
        await Revoke(user.Id, null, ct);
        await codes.Consume(user.Id, EmailCodePurpose.VerifyEmail, ct);
        Audit(user.Id, "auth.passwordReset");
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task DeleteAccount(Guid owner, string password, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(owner, ct);
        var user = await users.FindByIdAsync(owner.ToString()) ?? throw InvalidCredentials();
        if (!(await signIn.CheckPasswordSignInAsync(user, password, lockoutOnFailure: true)).Succeeded)
        {
            await transaction.CommitAsync(ct);
            throw InvalidCredentials();
        }
        var keys = await db.Documents.AsNoTracking().Where(d => d.OwnerId == owner).Select(d => d.StorageKey).ToListAsync(ct);
        Ensure(await users.DeleteAsync(user));
        await transaction.CommitAsync(ct);
        foreach (var key in keys) await files.DeleteAsync(Guid.Parse(key), ct);
    }

    private async Task LockGoogleAccount(User user, CancellationToken ct)
    {
        await db.LockTransaction(user.Id.ToString(), ct);
        await db.Entry(user).ReloadAsync(ct);
        if (db.Entry(user).State == EntityState.Detached || user.DisabledAt.HasValue || await users.IsLockedOutAsync(user))
            throw InvalidCredentials();
    }

    private static string DisplayName(GoogleIdentity identity, string email)
    {
        var name = identity.Name?.Trim();
        if (!string.IsNullOrEmpty(name) && name.Length >= 2) return name.Length <= 40 ? name : name[..40];
        var local = email.Split('@')[0].Trim();
        return local.Length >= 2 ? local[..Math.Min(local.Length, 40)] : "Google learner";
    }

    private async Task<string?> Language(Guid owner, CancellationToken ct) =>
        await db.Preferences.AsNoTracking().Where(p => p.UserId == owner).Select(p => p.Language).SingleOrDefaultAsync(ct);

    private async Task SendIfAvailable(EmailMessage message, CancellationToken ct)
    {
        try { await email.SendAsync(message, ct); }
        // Delivery status must not disclose whether the account exists. The transport logs failures.
        catch (EmailDeliveryException) { }
    }

    private async Task<IssuedSession> NewSession(User user, Guid family, DateTimeOffset expires, string? action, CancellationToken ct)
    {
        var raw = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        db.RefreshTokens.Add(new() { OwnerId = user.Id, Family = family, ExpiresAt = expires, Hash = Hash(raw) });
        if (action is not null) Audit(user.Id, action);
        await db.SaveChangesAsync(ct);
        var account = await Account(user, ct);
        var access = issuer.Issue(account, family, user.SecurityStamp!);
        return new(new(access.Token, access.ExpiresAt, account), raw, expires);
    }

    private Task<int> Revoke(Guid owner, Guid? family, CancellationToken ct) => db.RefreshTokens
        .Where(r => r.OwnerId == owner && (!family.HasValue || r.Family == family) && r.RevokedAt == null)
        .ExecuteUpdateAsync(update => update.SetProperty(r => r.RevokedAt, Now), ct);

    private void Audit(Guid owner, string action) => db.Audit.Add(new AuditEvent { OwnerId = owner, Action = action });
    private static string Hash(string raw) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));

    private static void Ensure(IdentityResult result, bool registration = false)
    {
        if (result.Succeeded) return;
        if (registration) throw RequestProblem.Invalid("Could not register with those details.");
        throw RequestProblem.Invalid("The account operation could not be completed with the supplied details.");
    }

    private static class DummyHash
    {
        public static readonly PasswordHasher<User> Value = new();
        public static readonly string PasswordHash = Value.HashPassword(new(), Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));
    }
}
