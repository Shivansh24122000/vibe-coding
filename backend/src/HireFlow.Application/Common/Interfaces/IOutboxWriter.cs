using HireFlow.Application.Common.Models;

namespace HireFlow.Application.Common.Interfaces;

/// <summary>
/// Stages a durable outbox message on the current unit of work. Implementations must not call
/// SaveChanges themselves: the caller commits the message in the same transaction as the state change.
/// </summary>
public interface IOutboxWriter
{
    Task EnqueueAsync(OutboxEnvelope envelope, CancellationToken cancellationToken = default);
}
