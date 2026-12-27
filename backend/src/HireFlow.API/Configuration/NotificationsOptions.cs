using System.ComponentModel.DataAnnotations;

namespace HireFlow.API.Configuration;

public sealed class NotificationsOptions
{
    public const string SectionName = "Notifications";

    [Range(1, 20)]
    public int MaxAttempts { get; set; } = 5;
}
