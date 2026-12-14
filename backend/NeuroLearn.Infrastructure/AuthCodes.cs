using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace NeuroLearn.Infrastructure;

/// <summary>Derived key material for authentication codes, kept separate from the JWT signing key so a leak of
/// one purpose does not automatically grant the other. Registered once by the API project from the configured
/// signing secret.</summary>
public sealed record AuthCodeKey(byte[] Value);

public sealed class AuthCodeOptions
{
    public int LifetimeMinutes { get; set; } = 10;
    public int ResendCooldownSeconds { get; set; } = 60;
    public int MaxAttempts { get; set; } = 5;
    public int MaxSendsPerHour { get; set; } = 5;
}

/// <summary>
/// Issues and checks six-digit authentication codes. Codes are never stored in plaintext: each row holds a
/// keyed HMAC-SHA256 hash plus a random per-row salt. Verification increments an attempt counter on the same row
/// (under the caller's owner lock) so a brute-force run is bounded per account rather than only per IP.
/// </summary>
public sealed class AuthCodes(LearningDb db, AuthCodeKey key, IOptions<AuthCodeOptions> options, TimeProvider clock)
{
    private AuthCodeOptions Options => options.Value;
    private DateTimeOffset Now => clock.GetUtcNow();

    public int LifetimeMinutes => Math.Clamp(Options.LifetimeMinutes, 1, 60);
    public int ResendCooldownSeconds => Math.Max(1, Options.ResendCooldownSeconds);

    public async Task<string?> IssueVerificationAsync(Guid owner, CancellationToken ct)
    {
        var row = await ReserveSendAsync(owner, EmailCodePurpose.VerifyEmail, ct);
        if (row is null) return null;

        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
        row.Salt = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
        row.Hash = Hash(row.Salt, row.Purpose, code);
        row.ExpiresAt = Now.AddMinutes(LifetimeMinutes);
        row.Attempts = 0;
        row.ConsumedAt = null;
        return code;
    }

    // Password reset uses Identity tokens; its row records only per-account send pacing, never the token.
    public async Task<bool> ReservePasswordResetAsync(Guid owner, CancellationToken ct) =>
        await ReserveSendAsync(owner, EmailCodePurpose.ResetPassword, ct) is not null;

    private async Task<EmailCode?> ReserveSendAsync(Guid owner, EmailCodePurpose purpose, CancellationToken ct)
    {
        var now = Now;
        var row = await db.EmailCodes.SingleOrDefaultAsync(c => c.OwnerId == owner && c.Purpose == purpose, ct);
        if (row?.LastSentAt is { } last && last + TimeSpan.FromSeconds(ResendCooldownSeconds) > now)
            return null;
        if (row is not null && row.SendCount >= Math.Max(1, Options.MaxSendsPerHour) &&
            row.SendWindowStartedAt is { } window && window + TimeSpan.FromHours(1) > now)
            return null;

        if (row is null)
        {
            row = new EmailCode { OwnerId = owner, Purpose = purpose, ExpiresAt = now };
            db.EmailCodes.Add(row);
        }
        row.LastSentAt = now;
        if (row.SendWindowStartedAt is null || row.SendWindowStartedAt + TimeSpan.FromHours(1) <= now)
        {
            row.SendWindowStartedAt = now;
            row.SendCount = 0;
        }
        row.SendCount++;
        return row;
    }

    /// <summary>Checks a code and updates the row. The caller must save the unit of work even when this returns
    /// false, so the failed-attempt counter is persisted.</summary>
    public async Task<bool> VerifyAsync(Guid owner, EmailCodePurpose purpose, string code, CancellationToken ct)
    {
        var row = await db.EmailCodes.SingleOrDefaultAsync(c => c.OwnerId == owner && c.Purpose == purpose, ct);
        if (row is null || row.ConsumedAt is not null || row.ExpiresAt <= Now || row.Attempts >= Math.Max(1, Options.MaxAttempts))
            return false;
        var expected = Encoding.ASCII.GetBytes(row.Hash);
        var actual = Encoding.ASCII.GetBytes(Hash(row.Salt, purpose, code.Trim()));
        row.Attempts++;
        if (!CryptographicOperations.FixedTimeEquals(expected, actual)) return false;
        row.ConsumedAt = Now;
        return true;
    }

    /// <summary>Invalidates the code for a purpose after a password reset or an explicit confirmation.</summary>
    public Task Consume(Guid owner, EmailCodePurpose purpose, CancellationToken ct) => db.EmailCodes
        .Where(c => c.OwnerId == owner && c.Purpose == purpose && c.ConsumedAt == null)
        .ExecuteUpdateAsync(update => update.SetProperty(c => c.ConsumedAt, Now), ct);

    private string Hash(string salt, EmailCodePurpose purpose, string code) =>
        Convert.ToHexString(HMACSHA256.HashData(key.Value, Encoding.UTF8.GetBytes($"{purpose}:{salt}:{code}")));
}
