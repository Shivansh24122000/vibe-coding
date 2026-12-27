namespace HireFlow.Application.Common.Models;

/// <summary>
/// Audit record passed by application handlers. Contains only actor/time/entity/action/state/reason.
/// </summary>
public sealed record AuditLogEntry(
    Guid? ActorUserId,
    string ObjectType,
    string ObjectId,
    string Action,
    string? FromState,
    string? ToState,
    string? ReasonCode,
    string TraceId);
