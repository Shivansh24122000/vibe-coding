namespace HireFlow.Domain.Common;

/// <summary>
/// Append-only audit record. Contains actor, time, entity, action, state transition and reason only —
/// never request bodies, tokens, resumes, salary values, contact details or evaluation comments.
/// </summary>
public sealed class AuditLog
{
    public long AuditId { get; set; }

    public Guid? ActorUserId { get; set; }

    public string ObjectType { get; set; } = string.Empty;

    public string ObjectId { get; set; } = string.Empty;

    public string Action { get; set; } = string.Empty;

    public string? FromState { get; set; }

    public string? ToState { get; set; }

    public string? ReasonCode { get; set; }

    public string TraceId { get; set; } = string.Empty;

    public DateTime OccurredAtUtc { get; set; }
}
