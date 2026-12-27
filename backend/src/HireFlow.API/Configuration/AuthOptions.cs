using System.ComponentModel.DataAnnotations;

namespace HireFlow.API.Configuration;

public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    [Required(AllowEmptyStrings = false)]
    public string Issuer { get; set; } = string.Empty;

    [Required(AllowEmptyStrings = false)]
    public string Audience { get; set; } = string.Empty;

    [Required(AllowEmptyStrings = false)]
    [MinLength(32, ErrorMessage = "Auth:SigningKey must be at least 32 characters.")]
    public string SigningKey { get; set; } = string.Empty;

    [Range(1, 120)]
    public int AccessMinutes { get; set; } = 10;

    [Range(1, 60)]
    public int RefreshDays { get; set; } = 7;
}
