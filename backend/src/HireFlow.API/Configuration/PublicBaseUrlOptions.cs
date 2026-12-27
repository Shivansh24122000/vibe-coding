using System.ComponentModel.DataAnnotations;

namespace HireFlow.API.Configuration;

public sealed class PublicBaseUrlOptions
{
    [Required(AllowEmptyStrings = false)]
    [Url]
    public string PublicBaseUrl { get; set; } = string.Empty;
}
