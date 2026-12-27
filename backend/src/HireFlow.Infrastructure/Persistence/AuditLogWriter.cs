using HireFlow.Application.Common.Interfaces;
using HireFlow.Application.Common.Models;
using HireFlow.Domain.Common;

namespace HireFlow.Infrastructure.Persistence;

public sealed class AuditLogWriter : IAuditLogWriter
{
    private readonly HireFlowDbContext _dbContext;
    private readonly TimeProvider _timeProvider;

    public AuditLogWriter(HireFlowDbContext dbContext, TimeProvider timeProvider)
    {
        _dbContext = dbContext;
        _timeProvider = timeProvider;
    }

    public Task WriteAsync(AuditLogEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(entry.ObjectType))
        {
            throw new ArgumentException("ObjectType is required.", nameof(entry));
        }

        if (string.IsNullOrWhiteSpace(entry.ObjectId))
        {
            throw new ArgumentException("ObjectId is required.", nameof(entry));
        }

        if (string.IsNullOrWhiteSpace(entry.Action))
        {
            throw new ArgumentException("Action is required.", nameof(entry));
        }

        if (string.IsNullOrWhiteSpace(entry.TraceId))
        {
            throw new ArgumentException("TraceId is required.", nameof(entry));
        }

        _dbContext.AuditLogs.Add(new AuditLog
        {
            ActorUserId = entry.ActorUserId,
            ObjectType = entry.ObjectType,
            ObjectId = entry.ObjectId,
            Action = entry.Action,
            FromState = entry.FromState,
            ToState = entry.ToState,
            ReasonCode = entry.ReasonCode,
            TraceId = entry.TraceId,
            OccurredAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
        });

        return Task.CompletedTask;
    }
}
