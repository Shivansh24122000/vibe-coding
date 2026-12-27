namespace HireFlow.Domain.Common;

/// <summary>Canonical queued/processing states for durable outbox messages.</summary>
public static class OutboxMessageStatus
{
    public const string Pending = "Pending";
    public const string Processing = "Processing";
    public const string Processed = "Processed";
    public const string Failed = "Failed";

    public static readonly IReadOnlyList<string> All = [Pending, Processing, Processed, Failed];
}

/// <summary>
/// Durable event written in the same transaction as the state change that requires notification.
/// </summary>
public sealed class OutboxMessage
{
    public Guid EventId { get; set; }

    public string EventKey { get; set; } = string.Empty;

    public string EventType { get; set; } = string.Empty;

    public string EntityId { get; set; } = string.Empty;

    public string PayloadJson { get; set; } = "{}";

    public string Status { get; set; } = OutboxMessageStatus.Pending;

    public int Attempts { get; set; }

    public DateTime NextAttemptUtc { get; set; }

    public DateTime? LeaseUntilUtc { get; set; }

    public DateTime CreatedAtUtc { get; set; }
}
