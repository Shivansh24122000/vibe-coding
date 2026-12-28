using System.ComponentModel.DataAnnotations;

namespace HireFlow.Infrastructure.Identity;

/// <summary>
/// Refresh-token lifetime from the shared Auth configuration section. The API also validates the
/// complete AuthOptions contract at startup; this binding lets Infrastructure issue sessions.
/// </summary>
public sealed class RefreshTokenOptions
{
    public const string SectionName = "Auth";

    [Range(1, 60)]
    public int RefreshDays { get; set; } = 7;
}
