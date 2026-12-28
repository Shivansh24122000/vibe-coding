using System.ComponentModel.DataAnnotations;

namespace HireFlow.API.Configuration;

public sealed class EmailOptions
{
    public const string SectionName = "Email";

    [Required(AllowEmptyStrings = false)]
    public string Host { get; set; } = string.Empty;

    [EmailAddress]
    public string? FromAddress { get; set; }

    [Range(1, 65535)]
    public int Port { get; set; } = 1025;

    [Required(AllowEmptyStrings = false)]
    public string Username { get; set; } = string.Empty;

    [Required(AllowEmptyStrings = false)]
    public string Password { get; set; } = string.Empty;
}
