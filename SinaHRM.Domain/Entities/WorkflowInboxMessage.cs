using SinaHRM.Domain.Enums;

namespace SinaHRM.Domain.Entities;

public sealed class WorkflowInboxMessage
{
    private WorkflowInboxMessage()
    {
    }

    public int Id { get; private set; }

    public Guid EventId { get; private set; }

    public string EventType { get; private set; } = null!;

    public string PayloadJson { get; private set; } = null!;

    public WorkflowInboxStatus Status { get; private set; }

    public DateTimeOffset ReceivedAtUtc { get; private set; }

    public int AttemptCount { get; private set; }

    public int TotalAttemptCount { get; private set; }

    public DateTimeOffset NextAttemptAtUtc { get; private set; }

    public Guid? LeaseToken { get; private set; }

    public DateTimeOffset? LeaseExpiresAtUtc { get; private set; }

    public DateTimeOffset? LastAttemptAtUtc { get; private set; }

    public string? LastError { get; private set; }

    public DateTimeOffset? ProcessedAtUtc { get; private set; }

    public DateTimeOffset? DeadLetterAtUtc { get; private set; }

    public static WorkflowInboxMessage Create(
        Guid eventId,
        string payloadJson,
        DateTimeOffset receivedAtUtc)
        => Create(eventId, "workflow.completed.v1", payloadJson, receivedAtUtc);

    public static WorkflowInboxMessage Create(
        Guid eventId,
        string eventType,
        string payloadJson,
        DateTimeOffset receivedAtUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventType);
        ArgumentException.ThrowIfNullOrWhiteSpace(payloadJson);

        if (eventId == Guid.Empty)
        {
            throw new ArgumentException("EventId cannot be empty.", nameof(eventId));
        }

        return new WorkflowInboxMessage
        {
            EventId = eventId,
            EventType = eventType,
            PayloadJson = payloadJson,
            Status = WorkflowInboxStatus.Pending,
            ReceivedAtUtc = receivedAtUtc,
            AttemptCount = 0,
            TotalAttemptCount = 0,
            NextAttemptAtUtc = receivedAtUtc
        };
    }
}
