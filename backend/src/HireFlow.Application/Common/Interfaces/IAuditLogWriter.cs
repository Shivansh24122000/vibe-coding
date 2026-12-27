using HireFlow.Application.Common.Models;

namespace HireFlow.Application.Common.Interfaces;

/// <summary>
/// Stages an append-only audit record on the current unit of work. Implementations must not call
/// SaveChanges themselves: the caller commits the record in the same transaction as the state change.
/// </summary>
public interface IAuditLogWriter
{
    Task WriteAsync(AuditLogEntry entry, CancellationToken cancellationToken = default);
}
