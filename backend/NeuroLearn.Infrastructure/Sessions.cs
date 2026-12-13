using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using NeuroLearn.Application;
using NeuroLearn.Domain;

namespace NeuroLearn.Infrastructure;

public record IssuedSession(TokenDto Access, string Refresh, DateTimeOffset RefreshExpires);

public sealed class Sessions(LearningDb db, UserManager<User> users, SignInManager<User> signIn,
    IAccessTokenIssuer issuer, IPasswordResetDelivery delivery, PlatformSettings platformSettings, TimeProvider clock, IPrivateFiles files)
{
    private static RequestProblem InvalidCredentials() => new(401, "Invalid credentials or session");
    private DateTimeOffset Now => clock.GetUtcNow();

    public async Task<IssuedSession> Register(RegisterRequest input, CancellationToken ct)
    {
        if (!await platformSettings.RegistrationEnabledAsync(ct))
            throw new RequestProblem(403, "Registration is currently disabled");
        var name = input.Name.Trim();
        if (name.Length < 2) throw RequestProblem.Invalid("Display name must have at least two characters.");
        var email = input.Email.Trim();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var user = new User { Id = Guid.NewGuid(), UserName = email, Email = email };
        Ensure(await users.CreateAsync(user, input.Password), registration: true);
        Ensure(await users.AddToRoleAsync(user, "Student"));
        db.Profiles.Add(new() { UserId = user.Id, Name = name });
        db.Preferences.Add(new() { UserId = user.Id });
        var session = await NewSession(user, Guid.NewGuid(), Now.AddDays(30), "auth.registered", ct);
        await transaction.CommitAsync(ct);
        return session;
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
        var session = await NewSession(user, Guid.NewGuid(), Now.AddDays(30), "auth.login", ct);
        await transaction.CommitAsync(ct);
        return session;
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

    public async Task<AccountDto> Account(User user, CancellationToken ct) =>
        new(user.Id, await db.Profiles.AsNoTracking().Where(p => p.UserId == user.Id).Select(p => p.Name).SingleAsync(ct),
            (await users.GetRolesAsync(user)).Order().ToArray());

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

    public async Task Forgot(string email, CancellationToken ct)
    {
        if (!delivery.IsConfigured) throw new RequestProblem(503, "Password reset email delivery is not configured");
        var user = await users.FindByEmailAsync(email.Trim());
        if (user?.Email is null || user.DisabledAt.HasValue) return;
        var token = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(await users.GeneratePasswordResetTokenAsync(user)));
        await delivery.SendAsync(user.Email, token, ct);
    }

    public async Task Reset(ResetRequest input, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(input.Email.Trim()) ?? throw RequestProblem.Invalid("Invalid or expired reset token.");
        await using var transaction = await db.LockOwner(user.Id, ct);
        await db.Entry(user).ReloadAsync(ct);
        if (db.Entry(user).State == EntityState.Detached || user.DisabledAt.HasValue)
            throw RequestProblem.Invalid("Invalid or expired reset token.");
        string token;
        try { token = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(input.Token)); }
        catch (FormatException) { throw RequestProblem.Invalid("Invalid or expired reset token."); }
        Ensure(await users.ResetPasswordAsync(user, token, input.Password));
        await Revoke(user.Id, null, ct);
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
        foreach (var key in keys) files.Delete(Guid.Parse(key));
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
