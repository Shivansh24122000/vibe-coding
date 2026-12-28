using System.Security.Claims;
using System.Text;
using HireFlow.API.Configuration;
using HireFlow.Application.Auth;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace HireFlow.API.Auth;

/// <summary>
/// Issues short-lived HMAC-signed JWT access tokens bound to a refresh-token family session.
/// Tokens are returned only in response bodies and never persisted or logged.
/// </summary>
public sealed class JwtTokenIssuer(IOptions<AuthOptions> options, TimeProvider timeProvider)
{
    private readonly AuthOptions _options = options.Value;

    public IssuedAccessToken Issue(AuthenticatedAccount account, Guid sessionId)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var expiresAtUtc = now.AddMinutes(_options.AccessMinutes);

        var identity = new ClaimsIdentity();
        identity.AddClaim(new Claim(AuthClaims.UserId, account.UserId.ToString()));
        identity.AddClaim(new Claim(AuthClaims.Email, account.Email));
        identity.AddClaim(new Claim(AuthClaims.Name, account.DisplayName));
        identity.AddClaim(new Claim(AuthClaims.SecurityStamp, account.SecurityStamp));
        identity.AddClaim(new Claim(AuthClaims.SessionId, sessionId.ToString()));
        foreach (var role in account.Roles)
        {
            identity.AddClaim(new Claim(AuthClaims.Role, role));
        }

        foreach (var permission in account.Permissions)
        {
            identity.AddClaim(new Claim(AuthClaims.Permission, permission));
        }

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = _options.Issuer,
            Audience = _options.Audience,
            NotBefore = now,
            IssuedAt = now,
            Expires = expiresAtUtc,
            Subject = identity,
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.SigningKey)),
                SecurityAlgorithms.HmacSha256),
        };

        var token = new JsonWebTokenHandler().CreateToken(descriptor);
        return new IssuedAccessToken(token, (int)_options.AccessMinutes * 60);
    }
}

public sealed record IssuedAccessToken(string AccessToken, int ExpiresIn);
