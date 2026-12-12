using System.Reflection;
using System.Text.Json;
using SinaHRM.Application.Abstractions.Persistence;
using SinaHRM.Application.Integrations.WorkflowEngine.Contracts;
using SinaHRM.Application.Integrations.WorkflowEngine.Services;
using SinaHRM.Domain.Entities;
using Xunit;

namespace SinaHRM.Tests.Integrations.WorkflowEngine;

public sealed class WorkflowInboxProcessorTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task ProcessAsync_ValidRejection_ShouldForwardValidatedFieldsToRepository()
    {
        var eventId = Guid.NewGuid();
        var workflowInstanceId = Guid.NewGuid();
        var rejectedByUserId = Guid.NewGuid();
        var leaseToken = Guid.NewGuid();
        var rejectedAt = new DateTimeOffset(2026, 12, 1, 10, 30, 0, TimeSpan.Zero);
        var processedAt = rejectedAt.AddMinutes(2);
        var repository = new FakeWorkflowInboxRepository();
        var processor = new WorkflowInboxProcessor(repository);
        var message = CreateLeasedMessage(eventId, leaseToken, Serialize(new WorkflowRejectedEvent
        {
            EventId = eventId,
            WorkflowInstanceId = workflowInstanceId,
            BusinessType = "EmploymentContract",
            BusinessReference = "123",
            RejectedAtUtc = rejectedAt,
            RejectedByUserId = rejectedByUserId
        }), "workflow.rejected.v1");

        var outcome = await processor.ProcessAsync(message, processedAt, CancellationToken.None);

        Assert.Equal(WorkflowInboxCompletionOutcome.Rejected, outcome);
        Assert.Equal(1, repository.ProcessRejectionCalls);
        Assert.Equal(123, repository.ContractId);
        Assert.Equal(workflowInstanceId, repository.WorkflowInstanceId);
        Assert.Equal(rejectedAt, repository.RejectedAtUtc);
        Assert.Equal(rejectedByUserId, repository.RejectedByUserId);
        Assert.Equal(eventId, repository.EventId);
        Assert.Equal(leaseToken, repository.LeaseToken);
        Assert.Equal(processedAt, repository.ProcessedAtUtc);
        Assert.Equal(0, repository.DeadLetterCalls);
    }

    [Fact]
    public async Task ProcessAsync_ValidStageChanged_ShouldForwardStageFieldsToRepository()
    {
        var eventId = Guid.NewGuid();
        var workflowInstanceId = Guid.NewGuid();
        var leaseToken = Guid.NewGuid();
        var occurredAt = DateTimeOffset.UtcNow;
        var repository = new FakeWorkflowInboxRepository();
        var processor = new WorkflowInboxProcessor(repository);
        var stageEvent = new WorkflowStageChangedEvent
        {
            EventId = eventId,
            WorkflowInstanceId = workflowInstanceId,
            BusinessType = "EmploymentContract",
            BusinessReference = "123",
            CurrentNodeCode = "SIGN",
            OccurredAtUtc = occurredAt
        };
        var message = CreateLeasedMessage(
            eventId, leaseToken, Serialize(stageEvent), "workflow.stage-changed.v1");

        var outcome = await processor.ProcessAsync(message, occurredAt.AddSeconds(1), CancellationToken.None);

        Assert.Equal(WorkflowInboxCompletionOutcome.Processed, outcome);
        Assert.Equal(1, repository.ProcessStageChangeCalls);
        Assert.Equal(123, repository.ContractId);
        Assert.Equal(workflowInstanceId, repository.WorkflowInstanceId);
        Assert.Equal("SIGN", repository.CurrentNodeCode);
        Assert.Equal(eventId, repository.EventId);
        Assert.Equal(leaseToken, repository.LeaseToken);
        Assert.Equal(0, repository.DeadLetterCalls);
    }

    [Theory]
    [InlineData(WorkflowInboxStageChangeOutcome.Processed, WorkflowInboxCompletionOutcome.Processed)]
    [InlineData(WorkflowInboxStageChangeOutcome.AlreadyAdvanced, WorkflowInboxCompletionOutcome.AlreadyCompleted)]
    [InlineData(WorkflowInboxStageChangeOutcome.InvalidContractState, WorkflowInboxCompletionOutcome.InvalidContractState)]
    [InlineData(WorkflowInboxStageChangeOutcome.LeaseLost, WorkflowInboxCompletionOutcome.LeaseLost)]
    public async Task ProcessAsync_StageChanged_ShouldMapRepositoryOutcome(
        WorkflowInboxStageChangeOutcome repositoryOutcome,
        WorkflowInboxCompletionOutcome expectedOutcome)
    {
        var eventId = Guid.NewGuid();
        var stageEvent = new WorkflowStageChangedEvent
        {
            EventId = eventId,
            WorkflowInstanceId = Guid.NewGuid(),
            BusinessType = "EmploymentContract",
            BusinessReference = "123",
            CurrentNodeCode = "SIGN",
            OccurredAtUtc = DateTimeOffset.UtcNow
        };
        var repository = new FakeWorkflowInboxRepository { StageChangeOutcome = repositoryOutcome };
        var processor = new WorkflowInboxProcessor(repository);
        var message = CreateLeasedMessage(
            eventId, Guid.NewGuid(), Serialize(stageEvent), "workflow.stage-changed.v1");

        var outcome = await processor.ProcessAsync(message, DateTimeOffset.UtcNow, CancellationToken.None);

        Assert.Equal(expectedOutcome, outcome);
        Assert.Equal(1, repository.ProcessStageChangeCalls);
        Assert.Equal(0, repository.DeadLetterCalls);
    }

    [Fact]
    public async Task ProcessAsync_StageChanged_NonUtcTimestamp_ShouldMoveToDeadLetter()
    {
        var stageEvent = new WorkflowStageChangedEvent
        {
            EventId = Guid.NewGuid(),
            WorkflowInstanceId = Guid.NewGuid(),
            BusinessType = "EmploymentContract",
            BusinessReference = "123",
            CurrentNodeCode = "SIGN",
            OccurredAtUtc = new DateTimeOffset(2026, 12, 1, 13, 30, 0, TimeSpan.FromHours(3))
        };
        var repository = new FakeWorkflowInboxRepository();
        var processor = new WorkflowInboxProcessor(repository);
        var message = CreateLeasedMessage(
            stageEvent.EventId, Guid.NewGuid(), Serialize(stageEvent), "workflow.stage-changed.v1");

        var outcome = await processor.ProcessAsync(message, DateTimeOffset.UtcNow, CancellationToken.None);

        Assert.Equal(WorkflowInboxCompletionOutcome.InvalidContractState, outcome);
        Assert.Equal(1, repository.DeadLetterCalls);
        Assert.Equal(0, repository.ProcessStageChangeCalls);
    }

    [Fact]
    public async Task ProcessAsync_ValidCompletion_ShouldForwardValidatedFieldsToRepository()
    {
        var eventId = Guid.NewGuid();
        var workflowInstanceId = Guid.NewGuid();
        var leaseToken = Guid.NewGuid();
        var completedAt = new DateTimeOffset(2026, 12, 1, 10, 30, 0, TimeSpan.Zero);
        var processedAt = completedAt.AddMinutes(2);
        var repository = new FakeWorkflowInboxRepository();
        var processor = new WorkflowInboxProcessor(repository);
        var message = CreateLeasedMessage(eventId, leaseToken, Serialize(new WorkflowCompletedEvent
        {
            EventId = eventId,
            WorkflowInstanceId = workflowInstanceId,
            BusinessType = "EmploymentContract",
            BusinessReference = "123",
            CompletedAtUtc = completedAt,
            DocumentId = "document-1",
            DocumentVersion = "v3",
            DocumentHash = "sha256:abc"
        }));

        var outcome = await processor.ProcessAsync(message, processedAt, CancellationToken.None);

        Assert.Equal(WorkflowInboxCompletionOutcome.Processed, outcome);
        Assert.Equal(1, repository.ProcessCompletionCalls);
        Assert.Equal(123, repository.ContractId);
        Assert.Equal(workflowInstanceId, repository.WorkflowInstanceId);
        Assert.Equal(completedAt, repository.CompletedAtUtc);
        Assert.Equal(eventId, repository.EventId);
        Assert.Equal(leaseToken, repository.LeaseToken);
        Assert.Equal(processedAt, repository.ProcessedAtUtc);
        Assert.Equal(0, repository.DeadLetterCalls);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("{}")]
    public async Task ProcessAsync_MalformedOrEmptyPayload_ShouldMoveToDeadLetter(string payload)
    {
        var repository = new FakeWorkflowInboxRepository();
        var processor = new WorkflowInboxProcessor(repository);
        var message = CreateLeasedMessage(Guid.NewGuid(), Guid.NewGuid(), payload);

        var outcome = await processor.ProcessAsync(message, DateTimeOffset.UtcNow, CancellationToken.None);

        Assert.Equal(WorkflowInboxCompletionOutcome.InvalidContractState, outcome);
        Assert.Equal(1, repository.DeadLetterCalls);
        Assert.Equal(0, repository.ProcessCompletionCalls);
    }

    [Fact]
    public async Task ProcessAsync_EventIdMismatch_ShouldMoveToDeadLetter()
    {
        var messageEventId = Guid.NewGuid();
        var repository = new FakeWorkflowInboxRepository();
        var processor = new WorkflowInboxProcessor(repository);
        var message = CreateLeasedMessage(messageEventId, Guid.NewGuid(), Serialize(CreateValidEvent() with
        {
            EventId = Guid.NewGuid()
        }));

        var outcome = await processor.ProcessAsync(message, DateTimeOffset.UtcNow, CancellationToken.None);

        Assert.Equal(WorkflowInboxCompletionOutcome.InvalidContractState, outcome);
        Assert.Equal(1, repository.DeadLetterCalls);
        Assert.Contains("invalid required fields", repository.DeadLetterError);
        Assert.Equal(0, repository.ProcessCompletionCalls);
    }

    [Theory]
    [InlineData("Employee", "123")]
    [InlineData("EmploymentContract", "0")]
    [InlineData("EmploymentContract", "-1")]
    [InlineData("EmploymentContract", "00123")]
    [InlineData("EmploymentContract", "12A")]
    public async Task ProcessAsync_UnsupportedBusinessTypeOrReference_ShouldMoveToDeadLetter(
        string businessType,
        string businessReference)
    {
        var repository = new FakeWorkflowInboxRepository();
        var processor = new WorkflowInboxProcessor(repository);
        var completion = CreateValidEvent() with
        {
            BusinessType = businessType,
            BusinessReference = businessReference
        };
        var message = CreateLeasedMessage(completion.EventId, Guid.NewGuid(), Serialize(completion));

        var outcome = await processor.ProcessAsync(message, DateTimeOffset.UtcNow, CancellationToken.None);

        Assert.Equal(WorkflowInboxCompletionOutcome.InvalidContractState, outcome);
        Assert.Equal(1, repository.DeadLetterCalls);
        Assert.Equal(0, repository.ProcessCompletionCalls);
    }

    [Fact]
    public async Task ProcessAsync_NonUtcCompletionTimestamp_ShouldMoveToDeadLetter()
    {
        var repository = new FakeWorkflowInboxRepository();
        var processor = new WorkflowInboxProcessor(repository);
        var completion = CreateValidEvent() with
        {
            CompletedAtUtc = new DateTimeOffset(2026, 12, 1, 13, 30, 0, TimeSpan.FromHours(3))
        };
        var message = CreateLeasedMessage(completion.EventId, Guid.NewGuid(), Serialize(completion));

        var outcome = await processor.ProcessAsync(message, DateTimeOffset.UtcNow, CancellationToken.None);

        Assert.Equal(WorkflowInboxCompletionOutcome.InvalidContractState, outcome);
        Assert.Equal(1, repository.DeadLetterCalls);
        Assert.Equal(0, repository.ProcessCompletionCalls);
    }

    [Theory]
    [InlineData("document-1", null, "sha256:abc")]
    [InlineData("document-1", "v1", null)]
    [InlineData(null, "v1", "sha256:abc")]
    [InlineData("", "v1", "sha256:abc")]
    public async Task ProcessAsync_PartialDocumentMetadata_ShouldMoveToDeadLetter(
        string? documentId,
        string? documentVersion,
        string? documentHash)
    {
        var repository = new FakeWorkflowInboxRepository();
        var processor = new WorkflowInboxProcessor(repository);
        var completion = CreateValidEvent() with
        {
            DocumentId = documentId,
            DocumentVersion = documentVersion,
            DocumentHash = documentHash
        };
        var message = CreateLeasedMessage(completion.EventId, Guid.NewGuid(), Serialize(completion));

        var outcome = await processor.ProcessAsync(message, DateTimeOffset.UtcNow, CancellationToken.None);

        Assert.Equal(WorkflowInboxCompletionOutcome.InvalidContractState, outcome);
        Assert.Equal(1, repository.DeadLetterCalls);
        Assert.Contains("must be provided together", repository.DeadLetterError);
        Assert.Equal(0, repository.ProcessCompletionCalls);
    }

    [Fact]
    public async Task ProcessAsync_NoLeaseToken_ShouldReturnLeaseLostWithoutRepositoryCalls()
    {
        var repository = new FakeWorkflowInboxRepository();
        var processor = new WorkflowInboxProcessor(repository);
        var message = WorkflowInboxMessage.Create(
            Guid.NewGuid(),
            Serialize(CreateValidEvent()),
            DateTimeOffset.UtcNow);

        var outcome = await processor.ProcessAsync(message, DateTimeOffset.UtcNow, CancellationToken.None);

        Assert.Equal(WorkflowInboxCompletionOutcome.LeaseLost, outcome);
        Assert.Equal(0, repository.DeadLetterCalls);
        Assert.Equal(0, repository.ProcessCompletionCalls);
    }

    [Theory]
    [InlineData(false, WorkflowInboxCompletionOutcome.LeaseLost)]
    [InlineData(true, WorkflowInboxCompletionOutcome.InvalidContractState)]
    public async Task ProcessAsync_InvalidPayload_ShouldReflectDeadLetterLeaseResult(
        bool deadLetterSucceeded,
        WorkflowInboxCompletionOutcome expectedOutcome)
    {
        var repository = new FakeWorkflowInboxRepository
        {
            DeadLetterResult = deadLetterSucceeded
        };
        var processor = new WorkflowInboxProcessor(repository);
        var message = CreateLeasedMessage(Guid.NewGuid(), Guid.NewGuid(), "{");

        var outcome = await processor.ProcessAsync(message, DateTimeOffset.UtcNow, CancellationToken.None);

        Assert.Equal(expectedOutcome, outcome);
        Assert.Equal(1, repository.DeadLetterCalls);
    }

    private static WorkflowCompletedEvent CreateValidEvent() => new()
    {
        EventId = Guid.NewGuid(),
        WorkflowInstanceId = Guid.NewGuid(),
        BusinessType = "EmploymentContract",
        BusinessReference = "123",
        CompletedAtUtc = DateTimeOffset.UtcNow
    };

    private static string Serialize<T>(T value)
        => JsonSerializer.Serialize(value, JsonOptions);

    private static WorkflowInboxMessage CreateLeasedMessage(
        Guid eventId, Guid leaseToken, string payload, string eventType = "workflow.completed.v1")
    {
        var message = WorkflowInboxMessage.Create(eventId, eventType, payload, DateTimeOffset.UtcNow);
        typeof(WorkflowInboxMessage)
            .GetProperty(nameof(WorkflowInboxMessage.LeaseToken), BindingFlags.Instance | BindingFlags.Public)!
            .SetValue(message, leaseToken);
        return message;
    }

    private sealed class FakeWorkflowInboxRepository : IWorkflowInboxRepository
    {
        public bool DeadLetterResult { get; set; } = true;
        public int DeadLetterCalls { get; private set; }
        public int ProcessCompletionCalls { get; private set; }
        public int ProcessRejectionCalls { get; private set; }
        public int ProcessStageChangeCalls { get; private set; }
        public WorkflowInboxStageChangeOutcome StageChangeOutcome { get; set; } = WorkflowInboxStageChangeOutcome.Processed;
        public string? CurrentNodeCode { get; private set; }
        public Guid RejectedByUserId { get; private set; }
        public DateTimeOffset RejectedAtUtc { get; private set; }
        public string? DeadLetterError { get; private set; }
        public int ContractId { get; private set; }
        public Guid WorkflowInstanceId { get; private set; }
        public DateTimeOffset CompletedAtUtc { get; private set; }
        public Guid EventId { get; private set; }
        public Guid LeaseToken { get; private set; }
        public DateTimeOffset ProcessedAtUtc { get; private set; }

        public Task<WorkflowInboxRecordOutcome> RecordAsync(WorkflowInboxMessage message, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<WorkflowInboxMessage>> ClaimBatchAsync(
            int batchSize, DateTimeOffset nowUtc, DateTimeOffset leaseExpiresAtUtc,
            int maxAttempts, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<bool> MarkProcessedAsync(Guid eventId, Guid leaseToken, DateTimeOffset processedAtUtc, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<bool> ScheduleRetryAsync(
            Guid eventId, Guid leaseToken, DateTimeOffset nextAttemptAtUtc,
            string error, int maxAttempts, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<bool> MoveToDeadLetterAsync(
            Guid eventId, Guid leaseToken, string error, CancellationToken cancellationToken)
        {
            DeadLetterCalls++;
            DeadLetterError = error;
            return Task.FromResult(DeadLetterResult);
        }

        public Task<bool> ReplayDeadLetterAsync(Guid eventId, DateTimeOffset replayedAtUtc, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<int> ReapExpiredLeasesAsync(int batchSize, int maxAttempts, DateTimeOffset nowUtc, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<WorkflowInboxRejectionOutcome> ProcessRejectionAsync(
            int contractId,
            Guid workflowInstanceId,
            DateTimeOffset rejectedAtUtc,
            Guid rejectedByUserId,
            Guid eventId,
            Guid leaseToken,
            DateTimeOffset processedAtUtc,
            CancellationToken cancellationToken)
        {
            ProcessRejectionCalls++;
            ContractId = contractId;
            WorkflowInstanceId = workflowInstanceId;
            RejectedAtUtc = rejectedAtUtc;
            RejectedByUserId = rejectedByUserId;
            EventId = eventId;
            LeaseToken = leaseToken;
            ProcessedAtUtc = processedAtUtc;
            return Task.FromResult(WorkflowInboxRejectionOutcome.Processed);
        }

        public Task<WorkflowInboxStageChangeOutcome> ProcessStageChangeAsync(
            int contractId,
            Guid workflowInstanceId,
            string currentNodeCode,
            Guid eventId,
            Guid leaseToken,
            DateTimeOffset processedAtUtc,
            CancellationToken cancellationToken)
        {
            ProcessStageChangeCalls++;
            ContractId = contractId;
            WorkflowInstanceId = workflowInstanceId;
            CurrentNodeCode = currentNodeCode;
            EventId = eventId;
            LeaseToken = leaseToken;
            ProcessedAtUtc = processedAtUtc;
            return Task.FromResult(StageChangeOutcome);
        }

        public Task<WorkflowInboxCompletionOutcome> ProcessCompletionAsync(
            int contractId,
            Guid workflowInstanceId,
            DateTimeOffset completedAtUtc,
            Guid eventId,
            Guid leaseToken,
            DateTimeOffset processedAtUtc,
            CancellationToken cancellationToken)
        {
            ProcessCompletionCalls++;
            ContractId = contractId;
            WorkflowInstanceId = workflowInstanceId;
            CompletedAtUtc = completedAtUtc;
            EventId = eventId;
            LeaseToken = leaseToken;
            ProcessedAtUtc = processedAtUtc;
            return Task.FromResult(WorkflowInboxCompletionOutcome.Processed);
        }
    }
}
