using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using NeuroLearn.Application;
using NeuroLearn.Infrastructure;

namespace NeuroLearn.API;

public sealed record JwtConfiguration(string Issuer, string Audience, SymmetricSecurityKey Key);

public sealed class AccessTokens(JwtConfiguration configuration, TimeProvider clock) : IAccessTokenIssuer
{
    public IssuedAccessToken Issue(AccountDto account, Guid family, string securityStamp)
    {
        var now = clock.GetUtcNow();
        var expires = now.AddMinutes(8);
        var claims = new List<Claim>
        {
            new("sub", account.UserId.ToString()), new("sid", family.ToString()), new("ver", securityStamp),
            new("jti", Guid.NewGuid().ToString())
        };
        claims.AddRange(account.Roles.Select(role => new Claim("role", role)));
        var token = new JwtSecurityToken(configuration.Issuer, configuration.Audience, claims, now.UtcDateTime,
            expires.UtcDateTime, new SigningCredentials(configuration.Key, SecurityAlgorithms.HmacSha256));
        return new(new JwtSecurityTokenHandler().WriteToken(token), expires);
    }
}

public static class Authentication
{
    public static IServiceCollection AddAccessTokens(this IServiceCollection services, IConfiguration config)
    {
        var material = config["Jwt:SigningKey"];
        if (string.IsNullOrWhiteSpace(material)) throw new InvalidOperationException("Set Jwt__SigningKey to at least 32 random bytes encoded as Base64.");
        byte[] key;
        try { key = Convert.FromBase64String(material); }
        catch (FormatException) { throw new InvalidOperationException("Jwt__SigningKey must be valid Base64."); }
        if (key.Length < 32) throw new InvalidOperationException("Jwt__SigningKey must contain at least 32 bytes.");
        var jwt = new JwtConfiguration(config["Jwt:Issuer"] ?? "NeuroLearn", config["Jwt:Audience"] ?? "NeuroLearn.Workspace", new(key));
        services.AddSingleton(jwt);
        // Domain-separated key for hashing email/reset codes; knowing the JWT key is already fatal, but keeping
        // the purposes separate means code material is never a prefix or reuse of the token signing secret.
        services.AddSingleton(new AuthCodeKey(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes("NeuroLearn.AuthCodes.v1"))));
        services.AddSingleton<IAccessTokenIssuer, AccessTokens>();
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
        {
            options.MapInboundClaims = false;
            options.IncludeErrorDetails = false;
            options.TokenValidationParameters = new()
            {
                ValidateIssuer = true, ValidIssuer = jwt.Issuer, ValidateAudience = true, ValidAudience = jwt.Audience,
                ValidateIssuerSigningKey = true, IssuerSigningKey = jwt.Key, ValidateLifetime = true, RequireExpirationTime = true,
                ValidAlgorithms = [SecurityAlgorithms.HmacSha256], NameClaimType = "sub", RoleClaimType = "role",
                ClockSkew = TimeSpan.FromSeconds(15)
            };
            options.Events = new()
            {
                OnTokenValidated = async context =>
                {
                    var stamp = context.Principal?.FindFirstValue("ver");
                    if (!Guid.TryParse(context.Principal?.FindFirstValue("sub"), out var user) ||
                        !Guid.TryParse(context.Principal?.FindFirstValue("sid"), out var family) || stamp is null)
                    {
                        context.Fail("Invalid session.");
                        return;
                    }
                    var ct = context.HttpContext.RequestAborted;
                    var db = context.HttpContext.RequestServices.GetRequiredService<LearningDb>();
                    var now = context.HttpContext.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow();
                    var active = await db.Users.AsNoTracking().AnyAsync(u => u.Id == user && u.DisabledAt == null && u.SecurityStamp == stamp &&
                        (u.LockoutEnd == null || u.LockoutEnd <= now) && db.RefreshTokens.Any(t =>
                            t.OwnerId == u.Id && t.Family == family && t.RevokedAt == null && t.ExpiresAt > now), ct);
                    if (!active) context.Fail("Invalid session.");
                }
            };
        });
        return services;
    }

    public static Guid Owner(this ClaimsPrincipal claims) => Guid.Parse(claims.FindFirstValue("sub")!);
    public static Guid Family(this ClaimsPrincipal claims) => Guid.Parse(claims.FindFirstValue("sid")!);
}
