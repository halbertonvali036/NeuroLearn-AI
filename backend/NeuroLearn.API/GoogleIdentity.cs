using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using NeuroLearn.Application;

namespace NeuroLearn.API;

/// <summary>Google Identity Services configuration. Only a public client ID is needed: the browser obtains an ID
/// token and the API validates its RS256 signature against Google's published keys, so no client secret is
/// stored anywhere. See docs/AUTHENTICATION.md for the console setup.</summary>
public sealed class GoogleOptions
{
    public string? ClientId { get; set; }
    public int ClockSkewSeconds { get; set; } = 60;
    public bool IsConfigured => !string.IsNullOrWhiteSpace(ClientId);
}

public sealed class GoogleIdentityException(string message) : Exception(message);

/// <summary>
/// Validates a Google ID token (the <c>credential</c> returned by Google Identity Services) locally: Google's
/// OpenID configuration and signing keys are fetched and cached, then the token's signature, issuer, audience
/// and lifetime are checked. No Google API call is made per sign-in and no secret is involved.
/// </summary>
public sealed class GoogleIdentityValidator(
    IOptions<GoogleOptions> options, IConfigurationManager<OpenIdConnectConfiguration> configurationManager) : IGoogleIdentityValidator
{
    private readonly JsonWebTokenHandler _handler = new();
    public bool IsConfigured => options.Value.IsConfigured;

    public async Task<GoogleIdentity> ValidateAsync(string credential, CancellationToken cancellationToken)
    {
        if (!IsConfigured) throw new GoogleIdentityException("Google sign-in is not configured.");
        OpenIdConnectConfiguration configuration;
        try { configuration = await configurationManager.GetConfigurationAsync(cancellationToken); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            throw new GoogleIdentityException("Google signing keys are unavailable.");
        }

        var result = await _handler.ValidateTokenAsync(credential, new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuers = ["https://accounts.google.com", "accounts.google.com"],
            ValidateAudience = true,
            ValidAudience = options.Value.ClientId,
            IgnoreTrailingSlashWhenValidatingAudience = false,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKeys = configuration.SigningKeys,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            ClockSkew = TimeSpan.FromSeconds(Math.Clamp(options.Value.ClockSkewSeconds, 0, 300))
        });
        if (result.Exception is SecurityTokenSignatureKeyNotFoundException)
            configurationManager.RequestRefresh();
        if (!result.IsValid || result.SecurityToken is not JsonWebToken token)
            throw new GoogleIdentityException("The Google credential is invalid or expired.");

        var subject = token.Subject ?? Claim(token, "sub");
        var email = Claim(token, "email");
        if (string.IsNullOrWhiteSpace(subject) || subject.Length > 128 || email is null ||
            email.Length > 254 || !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(email))
            throw new GoogleIdentityException("The Google credential is missing required claims.");
        var verified = bool.TryParse(Claim(token, "email_verified"), out var value) && value;
        // Google can vouch for current ownership of Gmail and managed Workspace mailboxes.
        // A third-party address can stay "verified" in Google even after mailbox ownership changes.
        var authoritative = verified && (email.EndsWith("@gmail.com", StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrWhiteSpace(Claim(token, "hd")));
        return new GoogleIdentity(subject, email, Claim(token, "name"), verified, authoritative);
    }

    private static string? Claim(JsonWebToken token, string type) => token.TryGetClaim(type, out var claim) ? claim.Value : null;
}
