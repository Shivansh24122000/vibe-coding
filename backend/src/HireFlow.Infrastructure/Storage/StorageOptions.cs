using System.ComponentModel.DataAnnotations;

namespace HireFlow.Infrastructure.Storage;

public sealed class StorageOptions
{
    public const string SectionName = "Storage";

    public const string LocalPrivate = "LocalPrivate";
    public const string AzureBlob = "AzureBlob";

    [Required(AllowEmptyStrings = false)]
    [RegularExpression("^(LocalPrivate|AzureBlob)$", ErrorMessage = "Storage:Provider must be LocalPrivate or AzureBlob.")]
    public string Provider { get; set; } = LocalPrivate;

    [Required(AllowEmptyStrings = false)]
    public string Root { get; set; } = string.Empty;

    public string? ConnectionString { get; set; }
}
