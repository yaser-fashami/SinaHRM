using System.Globalization;
using System.Text.Json;
using SinaHRM.Application.Abstractions.Persistence;
using SinaHRM.Application.Integrations.WorkflowEngine.Contracts;
using SinaHRM.Domain.Entities;

namespace SinaHRM.Application.Integrations.WorkflowEngine.Services;

public sealed class WorkflowInboxProcessor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private const string EmploymentContractBusinessType = "EmploymentContract";
    private readonly IWorkflowInboxRepository _repository;

    public WorkflowInboxProcessor(IWorkflowInboxRepository repository)
    {
        _repository = repository;
    }

    public async Task<WorkflowInboxCompletionOutcome> ProcessAsync(
        WorkflowInboxMessage inboxMessage,
        DateTimeOffset processedAtUtc,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(inboxMessage);
        if (inboxMessage.LeaseToken is not Guid leaseToken || leaseToken == Guid.Empty)
            return WorkflowInboxCompletionOutcome.LeaseLost;

        if (string.Equals(inboxMessage.EventType, "workflow.completed.v1", StringComparison.Ordinal))
            return await ProcessCompletionAsync(inboxMessage, leaseToken, processedAtUtc, cancellationToken);

        if (string.Equals(inboxMessage.EventType, "workflow.rejected.v1", StringComparison.Ordinal))
            return await ProcessRejectionAsync(inboxMessage, leaseToken, processedAtUtc, cancellationToken);

        if (string.Equals(inboxMessage.EventType, "workflow.stage-changed.v1", StringComparison.Ordinal))
            return await ProcessStageChangeAsync(inboxMessage, leaseToken, processedAtUtc, cancellationToken);

        var deadLettered = await _repository.MoveToDeadLetterAsync(
            inboxMessage.EventId, leaseToken, $"Unsupported inbox event type '{inboxMessage.EventType}'.", cancellationToken);
        return deadLettered
            ? WorkflowInboxCompletionOutcome.InvalidContractState
            : WorkflowInboxCompletionOutcome.LeaseLost;
    }

    private async Task<WorkflowInboxCompletionOutcome> ProcessStageChangeAsync(
        WorkflowInboxMessage inboxMessage,
        Guid leaseToken,
        DateTimeOffset processedAtUtc,
        CancellationToken cancellationToken)
    {
        WorkflowStageChangedEvent? stageChange;
        try
        {
            stageChange = JsonSerializer.Deserialize<WorkflowStageChangedEvent>(inboxMessage.PayloadJson, JsonOptions);
        }
        catch (JsonException)
        {
            var deadLettered = await _repository.MoveToDeadLetterAsync(
                inboxMessage.EventId, leaseToken, "Inbox payload is not a valid WorkflowStageChangedEvent JSON document.", cancellationToken);
            return deadLettered ? WorkflowInboxCompletionOutcome.InvalidContractState : WorkflowInboxCompletionOutcome.LeaseLost;
        }

        if (stageChange is null ||
            stageChange.EventId != inboxMessage.EventId ||
            stageChange.WorkflowInstanceId == Guid.Empty ||
            !string.Equals(stageChange.BusinessType, EmploymentContractBusinessType, StringComparison.Ordinal) ||
            !int.TryParse(stageChange.BusinessReference, NumberStyles.None, CultureInfo.InvariantCulture, out var contractId) ||
            contractId <= 0 ||
            !string.Equals(stageChange.BusinessReference, contractId.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(stageChange.CurrentNodeCode) ||
            stageChange.CurrentNodeCode.Length > 100 ||
            stageChange.OccurredAtUtc.Offset != TimeSpan.Zero)
        {
            var deadLettered = await _repository.MoveToDeadLetterAsync(
                inboxMessage.EventId, leaseToken, "Workflow stage-change payload contains an unsupported business reference or invalid required fields.", cancellationToken);
            return deadLettered ? WorkflowInboxCompletionOutcome.InvalidContractState : WorkflowInboxCompletionOutcome.LeaseLost;
        }

        var outcome = await _repository.ProcessStageChangeAsync(
            contractId, stageChange.WorkflowInstanceId, stageChange.CurrentNodeCode,
            inboxMessage.EventId, leaseToken, processedAtUtc, cancellationToken);

        return outcome switch
        {
            WorkflowInboxStageChangeOutcome.Processed => WorkflowInboxCompletionOutcome.Processed,
            WorkflowInboxStageChangeOutcome.AlreadyAdvanced => WorkflowInboxCompletionOutcome.AlreadyCompleted,
            WorkflowInboxStageChangeOutcome.InvalidContractState => WorkflowInboxCompletionOutcome.InvalidContractState,
            _ => WorkflowInboxCompletionOutcome.LeaseLost
        };
    }

    private async Task<WorkflowInboxCompletionOutcome> ProcessCompletionAsync(
        WorkflowInboxMessage inboxMessage,
        Guid leaseToken,
        DateTimeOffset processedAtUtc,
        CancellationToken cancellationToken)
    {
        WorkflowCompletedEvent? completion;
        try
        {
            completion = JsonSerializer.Deserialize<WorkflowCompletedEvent>(inboxMessage.PayloadJson, JsonOptions);
        }
        catch (JsonException)
        {
            var deadLettered = await _repository.MoveToDeadLetterAsync(
                inboxMessage.EventId, leaseToken, "Inbox payload is not a valid WorkflowCompletedEvent JSON document.", cancellationToken);
            return deadLettered ? WorkflowInboxCompletionOutcome.InvalidContractState : WorkflowInboxCompletionOutcome.LeaseLost;
        }

        if (completion is null ||
            completion.EventId != inboxMessage.EventId ||
            completion.WorkflowInstanceId == Guid.Empty ||
            !string.Equals(completion.BusinessType, EmploymentContractBusinessType, StringComparison.Ordinal) ||
            !int.TryParse(completion.BusinessReference, NumberStyles.None, CultureInfo.InvariantCulture, out var contractId) ||
            contractId <= 0 ||
            !string.Equals(completion.BusinessReference, contractId.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal) ||
            completion.CompletedAtUtc.Offset != TimeSpan.Zero)
        {
            var deadLettered = await _repository.MoveToDeadLetterAsync(
                inboxMessage.EventId, leaseToken, "Workflow completion payload contains an unsupported business reference or invalid required fields.", cancellationToken);
            return deadLettered ? WorkflowInboxCompletionOutcome.InvalidContractState : WorkflowInboxCompletionOutcome.LeaseLost;
        }

        var hasDocumentId = !string.IsNullOrWhiteSpace(completion.DocumentId);
        var hasDocumentVersion = !string.IsNullOrWhiteSpace(completion.DocumentVersion);
        var hasDocumentHash = !string.IsNullOrWhiteSpace(completion.DocumentHash);
        if (hasDocumentId != hasDocumentVersion || hasDocumentId != hasDocumentHash)
        {
            var deadLettered = await _repository.MoveToDeadLetterAsync(
                inboxMessage.EventId, leaseToken, "DocumentId, DocumentVersion and DocumentHash must be provided together.", cancellationToken);
            return deadLettered ? WorkflowInboxCompletionOutcome.InvalidContractState : WorkflowInboxCompletionOutcome.LeaseLost;
        }

        return await _repository.ProcessCompletionAsync(
            contractId, completion.WorkflowInstanceId, completion.CompletedAtUtc,
            inboxMessage.EventId, leaseToken, processedAtUtc, cancellationToken);
    }

    private async Task<WorkflowInboxCompletionOutcome> ProcessRejectionAsync(
        WorkflowInboxMessage inboxMessage,
        Guid leaseToken,
        DateTimeOffset processedAtUtc,
        CancellationToken cancellationToken)
    {
        WorkflowRejectedEvent? rejection;
        try
        {
            rejection = JsonSerializer.Deserialize<WorkflowRejectedEvent>(inboxMessage.PayloadJson, JsonOptions);
        }
        catch (JsonException)
        {
            var deadLettered = await _repository.MoveToDeadLetterAsync(
                inboxMessage.EventId, leaseToken, "Inbox payload is not a valid WorkflowRejectedEvent JSON document.", cancellationToken);
            return deadLettered ? WorkflowInboxCompletionOutcome.InvalidContractState : WorkflowInboxCompletionOutcome.LeaseLost;
        }

        if (rejection is null ||
            rejection.EventId != inboxMessage.EventId ||
            rejection.WorkflowInstanceId == Guid.Empty ||
            rejection.RejectedByUserId == Guid.Empty ||
            !string.Equals(rejection.BusinessType, EmploymentContractBusinessType, StringComparison.Ordinal) ||
            !int.TryParse(rejection.BusinessReference, NumberStyles.None, CultureInfo.InvariantCulture, out var contractId) ||
            contractId <= 0 ||
            !string.Equals(rejection.BusinessReference, contractId.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal) ||
            rejection.RejectedAtUtc.Offset != TimeSpan.Zero)
        {
            var deadLettered = await _repository.MoveToDeadLetterAsync(
                inboxMessage.EventId, leaseToken, "Workflow rejection payload contains an unsupported business reference or invalid required fields.", cancellationToken);
            return deadLettered ? WorkflowInboxCompletionOutcome.InvalidContractState : WorkflowInboxCompletionOutcome.LeaseLost;
        }

        var outcome = await _repository.ProcessRejectionAsync(
            contractId, rejection.WorkflowInstanceId, rejection.RejectedAtUtc,
            rejection.RejectedByUserId, inboxMessage.EventId, leaseToken,
            processedAtUtc, cancellationToken);

        return outcome switch
        {
            WorkflowInboxRejectionOutcome.Processed => WorkflowInboxCompletionOutcome.Rejected,
            WorkflowInboxRejectionOutcome.AlreadyRejected => WorkflowInboxCompletionOutcome.AlreadyRejected,
            WorkflowInboxRejectionOutcome.InvalidContractState => WorkflowInboxCompletionOutcome.InvalidContractState,
            _ => WorkflowInboxCompletionOutcome.LeaseLost
        };
    }
}
