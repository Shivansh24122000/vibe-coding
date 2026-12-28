namespace HireFlow.Infrastructure.Identity;

/// <summary>
/// Persisted refresh-token metadata. Only SHA-256 hashes of the opaque refresh token and its
/// paired CSRF token are stored; raw values exist only in the HTTP cookie pair.
/// </summary>
public sealed class RefreshToken
{
    public Guid TokenId { get; set; }

    public Guid UserId { get; set; }

    public byte[] TokenHash { get; set; } = [];

    public Guid FamilyId { get; set; }

    public byte[] CsrfTokenHash { get; set; } = [];

    public DateTime ExpiresAtUtc { get; set; }

    public DateTime? RevokedAtUtc { get; set; }

    public Guid? ReplacedByTokenId { get; set; }

    public DateTime CreatedAtUtc { get; set; }
}
