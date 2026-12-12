using System.Text.Json;
using SinaHRM.Application.Abstractions.Persistence;
using SinaHRM.Application.Integrations.WorkflowEngine.Contracts;
using SinaHRM.Application.Integrations.WorkflowEngine.Services;
using SinaHRM.Domain.Entities;
using Xunit;

namespace SinaHRM.Tests.Integrations.WorkflowEngine;

public sealed class WorkflowInboxServiceTests
{
    [Fact]
    public async Task RecordStageChangedAsync_ShouldUseReceiveTimeAndPreserveEventPayload()
    {
        var repository = new FakeWorkflowInboxRepository();
        var service = new WorkflowInboxService(repository);
        var message = new WorkflowStageChangedEvent
        {
            EventId = Guid.NewGuid(),
            WorkflowInstanceId = Guid.NewGuid(),
            BusinessType = "EmploymentContract",
            BusinessReference = "123",
            CurrentNodeCode = "SIGN",
            OccurredAtUtc = new DateTimeOffset(2026, 12, 1, 10, 30, 0, TimeSpan.Zero)
        };
        var before = DateTimeOffset.UtcNow;

        var outcome = await service.RecordStageChangedAsync(message);

        var after = DateTimeOffset.UtcNow;
        Assert.Equal(WorkflowInboxRecordOutcome.Accepted, outcome);
        Assert.NotNull(repository.RecordedMessage);
        Assert.Equal(message.EventId, repository.RecordedMessage!.EventId);
        Assert.Equal("workflow.stage-changed.v1", repository.RecordedMessage.EventType);
        Assert.InRange(repository.RecordedMessage.ReceivedAtUtc, before, after);
        Assert.Equal(repository.RecordedMessage.ReceivedAtUtc, repository.RecordedMessage.NextAttemptAtUtc);

        using var payload = JsonDocument.Parse(repository.RecordedMessage.PayloadJson);
        Assert.Equal(message.WorkflowInstanceId, payload.RootElement.GetProperty("workflowInstanceId").GetGuid());
        Assert.Equal(message.CurrentNodeCode, payload.RootElement.GetProperty("currentNodeCode").GetString());
        Assert.Equal(message.OccurredAtUtc, payload.RootElement.GetProperty("occurredAtUtc").GetDateTimeOffset());
    }

    [Fact]
    public async Task RecordStageChangedAsync_NonUtcTimestamp_ShouldRejectEvent()
    {
        var repository = new FakeWorkflowInboxRepository();
        var service = new WorkflowInboxService(repository);
        var message = new WorkflowStageChangedEvent
        {
            EventId = Guid.NewGuid(),
            WorkflowInstanceId = Guid.NewGuid(),
            BusinessType = "EmploymentContract",
            BusinessReference = "123",
            CurrentNodeCode = "SIGN",
            OccurredAtUtc = new DateTimeOffset(2026, 12, 1, 13, 30, 0, TimeSpan.FromHours(3))
        };

        await Assert.ThrowsAsync<ArgumentException>(() => service.RecordStageChangedAsync(message));
        Assert.Null(repository.RecordedMessage);
    }

    [Fact]
    public async Task RecordStageChangedAsync_OverlongNodeCode_ShouldRejectEvent()
    {
        var repository = new FakeWorkflowInboxRepository();
        var service = new WorkflowInboxService(repository);
        var message = new WorkflowStageChangedEvent
        {
            EventId = Guid.NewGuid(),
            WorkflowInstanceId = Guid.NewGuid(),
            BusinessType = "EmploymentContract",
            BusinessReference = "123",
            CurrentNodeCode = new string('A', 101),
            OccurredAtUtc = DateTimeOffset.UtcNow
        };

        await Assert.ThrowsAsync<ArgumentException>(() => service.RecordStageChangedAsync(message));
        Assert.Null(repository.RecordedMessage);
    }

    private sealed class FakeWorkflowInboxRepository : IWorkflowInboxRepository
    {
        public WorkflowInboxMessage? RecordedMessage { get; private set; }

        public Task<WorkflowInboxRecordOutcome> RecordAsync(
            WorkflowInboxMessage message,
            CancellationToken cancellationToken)
        {
            RecordedMessage = message;
            return Task.FromResult(WorkflowInboxRecordOutcome.Accepted);
        }

        public Task<IReadOnlyList<WorkflowInboxMessage>> ClaimBatchAsync(
            int batchSize, DateTimeOffset nowUtc, DateTimeOffset leaseExpiresAtUtc,
            int maxAttempts, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<bool> MarkProcessedAsync(
            Guid eventId, Guid leaseToken, DateTimeOffset processedAtUtc,
            CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<bool> ScheduleRetryAsync(
            Guid eventId, Guid leaseToken, DateTimeOffset nextAttemptAtUtc,
            string error, int maxAttempts, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<bool> MoveToDeadLetterAsync(
            Guid eventId, Guid leaseToken, string error,
            CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<bool> ReplayDeadLetterAsync(
            Guid eventId, DateTimeOffset replayedAtUtc,
            CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<int> ReapExpiredLeasesAsync(
            int batchSize, int maxAttempts, DateTimeOffset nowUtc,
            CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<WorkflowInboxRejectionOutcome> ProcessRejectionAsync(
            int contractId, Guid workflowInstanceId, DateTimeOffset rejectedAtUtc,
            Guid rejectedByUserId, Guid eventId, Guid leaseToken,
            DateTimeOffset processedAtUtc, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<WorkflowInboxStageChangeOutcome> ProcessStageChangeAsync(
            int contractId, Guid workflowInstanceId, string currentNodeCode,
            Guid eventId, Guid leaseToken, DateTimeOffset processedAtUtc,
            CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<WorkflowInboxCompletionOutcome> ProcessCompletionAsync(
            int contractId, Guid workflowInstanceId, DateTimeOffset completedAtUtc,
            Guid eventId, Guid leaseToken, DateTimeOffset processedAtUtc,
            CancellationToken cancellationToken)
            => throw new NotSupportedException();
    }
}
