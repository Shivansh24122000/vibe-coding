using System.ComponentModel.DataAnnotations;

namespace HireFlow.API.Configuration;

/// <summary>
/// Per-IP fixed-window limits for anonymous authentication endpoints. Values are optional config
/// overrides under Auth:RateLimit; production defaults throttle credential and reset abuse while
/// integration tests can raise them so unrelated scenarios do not consume each other's budget.
/// </summary>
public sealed class AuthRateLimitOptions
{
    public const string SectionName = "Auth:RateLimit";

    [Range(1, 10000)]
    public int PermitLimit { get; set; } = 30;

    [Range(1, 86400)]
    public int WindowSeconds { get; set; } = 60;

    [Range(1, 10000)]
    public int PasswordResetPermitLimit { get; set; } = 5;

    [Range(1, 86400)]
    public int PasswordResetWindowSeconds { get; set; } = 60;
}
