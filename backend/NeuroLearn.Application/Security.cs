namespace NeuroLearn.Application;

public record IssuedAccessToken(string Token, DateTimeOffset ExpiresAt);
public interface IAccessTokenIssuer
{
    IssuedAccessToken Issue(AccountDto account, Guid family, string securityStamp);
}
