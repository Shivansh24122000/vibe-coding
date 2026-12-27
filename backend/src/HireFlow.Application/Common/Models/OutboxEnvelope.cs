namespace HireFlow.Application.Common.Models;

/// <summary>
/// Minimal outbox event passed by application handlers. The writer assigns the event id, timestamps
/// and initial queue state. Payloads must stay minimal and must never contain secrets, tokens,
/// resumes, salary values, contact data or evaluation comments.
/// </summary>
public sealed record OutboxEnvelope(
    string EventKey,
    string EventType,
    string EntityId,
    string PayloadJson,
    DateTime? NextAttemptUtc = null);
