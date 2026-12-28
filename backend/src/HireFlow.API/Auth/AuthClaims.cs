namespace HireFlow.API.Auth;

/// <summary>
/// Claim names used by HireFlow-issued JWT access tokens. Tokens are validated with inbound claim
/// mapping disabled so these names stay stable. The security stamp claim lets password changes and
/// resets invalidate previously issued access tokens on the next protected request.
/// </summary>
public static class AuthClaims
{
    public const string UserId = "sub";
    public const string Email = "email";
    public const string Name = "name";
    public const string Role = "role";
    public const string Permission = "perm";
    public const string DepartmentId = "dept";
    public const string SecurityStamp = "sstamp";
    public const string SessionId = "sid";
}

/// <summary>Named rate-limit policies applied to anonymous and authenticated auth endpoints.</summary>
public static class AuthRateLimitPolicies
{
    public const string Auth = "auth";
    public const string PasswordReset = "password-reset";
}
