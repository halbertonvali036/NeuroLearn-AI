using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using NeuroLearn.API;
using Xunit;

namespace NeuroLearn.Tests;

public sealed class GoogleIdentityTests
{
    [Fact]
    public async Task RequiresTrustedSignatureIssuerAudienceAndLifetimeAndChecksMailboxAuthority()
    {
        const string issuer = "https://accounts.google.com";
        const string audience = "local-testing.apps.googleusercontent.com";
        using var trustedRsa = RSA.Create(2048);
        using var otherRsa = RSA.Create(2048);
        var trusted = new RsaSecurityKey(trustedRsa) { KeyId = "trusted" };
        var configuration = new OpenIdConnectConfiguration();
        configuration.SigningKeys.Add(trusted);
        var validator = new GoogleIdentityValidator(Options.Create(new GoogleOptions { ClientId = audience }),
            new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration));
        var handler = new JsonWebTokenHandler();
        var now = DateTime.UtcNow;

        string Credential(string address = "learner@gmail.com", string? domain = null, string iss = issuer,
            string aud = audience, SecurityKey? key = null, bool expired = false)
        {
            var claims = new Dictionary<string, object> { ["sub"] = "test-subject", ["email"] = address, ["email_verified"] = true };
            if (domain is not null) claims["hd"] = domain;
            return handler.CreateToken(new SecurityTokenDescriptor
            {
                Claims = claims, Issuer = iss, Audience = aud,
                IssuedAt = now.AddHours(-1), NotBefore = now.AddHours(-1),
                Expires = expired ? now.AddMinutes(-5) : now.AddMinutes(5),
                SigningCredentials = new SigningCredentials(key ?? trusted, SecurityAlgorithms.RsaSha256)
            });
        }

        var gmail = await validator.ValidateAsync(Credential(), CancellationToken.None);
        Assert.Equal("test-subject", gmail.Subject);
        Assert.True(gmail.EmailVerified);
        Assert.True(gmail.EmailAuthoritative);
        Assert.True((await validator.ValidateAsync(Credential("learner@example.test", "example.test"), CancellationToken.None)).EmailAuthoritative);
        Assert.False((await validator.ValidateAsync(Credential("learner@example.test"), CancellationToken.None)).EmailAuthoritative);
        foreach (var credential in new[]
        {
            Credential(iss: "https://example.test"), Credential(aud: audience + "/"),
            Credential(key: new RsaSecurityKey(otherRsa) { KeyId = "trusted" }), Credential(expired: true)
        })
            await Assert.ThrowsAsync<GoogleIdentityException>(() => validator.ValidateAsync(credential, CancellationToken.None));
    }
}
