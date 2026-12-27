using System.Text.Json;
using HireFlow.Application.Common.Interfaces;
using HireFlow.Application.Common.Models;
using HireFlow.Domain.Common;

namespace HireFlow.Infrastructure.Persistence;

public sealed class OutboxWriter : IOutboxWriter
{
    private readonly HireFlowDbContext _dbContext;
    private readonly TimeProvider _timeProvider;

    public OutboxWriter(HireFlowDbContext dbContext, TimeProvider timeProvider)
    {
        _dbContext = dbContext;
        _timeProvider = timeProvider;
    }

    public Task EnqueueAsync(OutboxEnvelope envelope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(envelope.EventKey))
        {
            throw new ArgumentException("EventKey is required.", nameof(envelope));
        }

        if (string.IsNullOrWhiteSpace(envelope.EventType))
        {
            throw new ArgumentException("EventType is required.", nameof(envelope));
        }

        if (string.IsNullOrWhiteSpace(envelope.EntityId))
        {
            throw new ArgumentException("EntityId is required.", nameof(envelope));
        }

        if (string.IsNullOrWhiteSpace(envelope.PayloadJson) || !IsValidJson(envelope.PayloadJson))
        {
            throw new ArgumentException("PayloadJson must be valid JSON.", nameof(envelope));
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;

        _dbContext.OutboxMessages.Add(new OutboxMessage
        {
            EventId = Guid.NewGuid(),
            EventKey = envelope.EventKey,
            EventType = envelope.EventType,
            EntityId = envelope.EntityId,
            PayloadJson = envelope.PayloadJson,
            Status = OutboxMessageStatus.Pending,
            Attempts = 0,
            NextAttemptUtc = envelope.NextAttemptUtc ?? now,
            LeaseUntilUtc = null,
            CreatedAtUtc = now,
        });

        return Task.CompletedTask;
    }

    private static bool IsValidJson(string payload)
    {
        try
        {
            using var _ = JsonDocument.Parse(payload);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
