using System.Security.Cryptography;
using System.Text;
using HireFlow.API.Configuration;
using HireFlow.Application.Auth;
using HireFlow.Application.Common.Exceptions;
using Microsoft.Extensions.Options;

namespace HireFlow.API.Auth;

public static class AuthCookies
{
    public const string Refresh = "hf_refresh";
    public const string Csrf = "hf_csrf";
    public const string CsrfHeader = "X-CSRF-Token";
    public const string CookiePath = "/api/v1/auth";
}

/// <summary>
/// Writes/clears the HttpOnly refresh cookie and the readable CSRF companion cookie, and enforces
/// Origin plus double-submit CSRF checks on cookie-authenticated auth endpoints.
/// </summary>
public sealed class AuthCookieService(IOptions<PublicBaseUrlOptions> publicBaseUrl)
{
    private readonly string? _publicOrigin = NormalizeOrigin(publicBaseUrl.Value.PublicBaseUrl);

    public void SetSessionCookies(HttpResponse response, IssuedSession session) =>
        AppendSessionCookies(response, session.RefreshToken, session.CsrfToken, session.ExpiresAtUtc);

    public void SetSessionCookies(HttpResponse response, RotatedSession session) =>
        AppendSessionCookies(response, session.RefreshToken, session.CsrfToken, session.ExpiresAtUtc);

    public void ClearSessionCookies(HttpResponse response)
    {
        var refreshOptions = BaseCookieOptions(httpOnly: true);
        refreshOptions.Expires = DateTimeOffset.UnixEpoch;
        response.Cookies.Delete(AuthCookies.Refresh, refreshOptions);

        var csrfOptions = BaseCookieOptions(httpOnly: false);
        csrfOptions.Expires = DateTimeOffset.UnixEpoch;
        response.Cookies.Delete(AuthCookies.Csrf, csrfOptions);
    }

    public void ValidateOrigin(HttpRequest request)
    {
        var originHeader = request.Headers.Origin.ToString().Trim();
        if (string.IsNullOrEmpty(originHeader)
            || originHeader.Contains(',')
            || !Uri.TryCreate(originHeader, UriKind.Absolute, out var origin)
            || (origin.Scheme != Uri.UriSchemeHttp && origin.Scheme != Uri.UriSchemeHttps))
        {
            throw InvalidOrigin();
        }

        var normalizedOrigin = origin.GetLeftPart(UriPartial.Authority);
        var requestOrigin = $"{request.Scheme}://{request.Host}";
        if (!string.Equals(normalizedOrigin, requestOrigin, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(normalizedOrigin, _publicOrigin, StringComparison.OrdinalIgnoreCase))
        {
            throw InvalidOrigin();
        }
    }

    public string ValidateCsrfPair(HttpRequest request)
    {
        var cookie = request.Cookies[AuthCookies.Csrf];
        var header = request.Headers[AuthCookies.CsrfHeader].ToString();
        if (string.IsNullOrWhiteSpace(cookie)
            || string.IsNullOrWhiteSpace(header)
            || !CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(cookie), Encoding.UTF8.GetBytes(header)))
        {
            throw new ForbiddenAppException(
                "The request could not be verified. Refresh the page and try again.", "CSRF_INVALID");
        }

        return header;
    }

    public string? RefreshCookie(HttpRequest request)
    {
        var value = request.Cookies[AuthCookies.Refresh];
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private static void AppendSessionCookies(
        HttpResponse response, string refreshToken, string csrfToken, DateTime expiresAtUtc)
    {
        var expires = new DateTimeOffset(DateTime.SpecifyKind(expiresAtUtc, DateTimeKind.Utc));
        var refreshOptions = BaseCookieOptions(httpOnly: true);
        refreshOptions.Expires = expires;
        response.Cookies.Append(AuthCookies.Refresh, refreshToken, refreshOptions);

        var csrfOptions = BaseCookieOptions(httpOnly: false);
        csrfOptions.Expires = expires;
        response.Cookies.Append(AuthCookies.Csrf, csrfToken, csrfOptions);
    }

    private static CookieOptions BaseCookieOptions(bool httpOnly) => new()
    {
        HttpOnly = httpOnly,
        Secure = true,
        SameSite = SameSiteMode.Strict,
        Path = AuthCookies.CookiePath,
        IsEssential = true,
    };

    private static string? NormalizeOrigin(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
            ? uri.GetLeftPart(UriPartial.Authority)
            : null;

    private static ForbiddenAppException InvalidOrigin() =>
        new("The request origin is not allowed.", "CSRF_ORIGIN_INVALID");
}
