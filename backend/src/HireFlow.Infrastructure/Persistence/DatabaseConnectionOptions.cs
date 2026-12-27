namespace HireFlow.Infrastructure.Persistence;

/// <summary>
/// Binds the ConnectionStrings configuration section. The HireFlow entry is a secret and must come
/// from user-secrets, environment variables or a deployment vault — never from committed files.
/// </summary>
public sealed class DatabaseConnectionOptions
{
    public const string SectionName = "ConnectionStrings";

    public string HireFlow { get; set; } = string.Empty;
}
