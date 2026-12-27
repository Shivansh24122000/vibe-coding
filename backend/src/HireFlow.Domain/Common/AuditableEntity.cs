namespace HireFlow.Domain.Common;

/// <summary>
/// Base for mutable business entities: audit columns plus a SQL Server rowversion concurrency token.
/// </summary>
public abstract class AuditableEntity
{
    public DateTime CreatedAtUtc { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public Guid? CreatedBy { get; set; }

    public Guid? UpdatedBy { get; set; }

    public byte[] RowVersion { get; set; } = [];
}
