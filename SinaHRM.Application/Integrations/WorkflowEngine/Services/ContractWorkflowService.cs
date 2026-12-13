using System.Globalization;
using SinaHRM.Application.Abstractions.Persistence;
using SinaHRM.Application.ContractManagement.Interfaces;
using SinaHRM.Application.Integrations.WorkflowEngine.Contracts;
using SinaHRM.Application.Integrations.WorkflowEngine.Interfaces;
using SinaHRM.Domain.Common;
using SinaHRM.Domain.Enums;
using SinaHRM.Domain.Exceptions;

namespace SinaHRM.Application.Integrations.WorkflowEngine.Services;

public sealed class ContractWorkflowService : IContractWorkflowService
{
    private const string WorkflowDefinitionCode = "CONTRACT_APPROVAL";
    private const string BusinessType = "EmploymentContract";
    private const int ContractSchemaVersion = 1;

    private readonly IEmploymentContractRepository _contractRepository;
    private readonly IWorkflowEngineGateway _workflowEngineGateway;
    private readonly IContractRejectionRepository? _contractRejectionRepository;

    public ContractWorkflowService(
        IEmploymentContractRepository contractRepository,
        IWorkflowEngineGateway workflowEngineGateway,
        IContractRejectionRepository? contractRejectionRepository = null)
    {
        _contractRepository = contractRepository;
        _workflowEngineGateway = workflowEngineGateway;
        _contractRejectionRepository = contractRejectionRepository;
    }

    public async Task<Result<IReadOnlyCollection<WorkflowTaskResponse>>> GetTasksForContractAsync(
        int contractId,
        CancellationToken cancellationToken)
    {
        if (contractId <= 0)
            return Result<IReadOnlyCollection<WorkflowTaskResponse>>.Failure(
                new Error("400", "Contract id must be a positive integer."));

        var workflowReference = await _contractRepository.GetWorkflowReferenceAsync(
            contractId,
            cancellationToken);

        if (workflowReference is null)
            return Result<IReadOnlyCollection<WorkflowTaskResponse>>.Failure(
                new Error("404", $"Employment contract '{contractId}' was not found."));

        if (workflowReference.WorkflowInstanceId is not Guid workflowInstanceId ||
            workflowInstanceId == Guid.Empty)
            return Result<IReadOnlyCollection<WorkflowTaskResponse>>.Failure(
                new Error("409", "The employment contract does not have an associated workflow instance."));

        var tasks = await _workflowEngineGateway.GetTasksAsync(
            workflowInstanceId,
            cancellationToken);

        return Result<IReadOnlyCollection<WorkflowTaskResponse>>.Success(tasks);
    }

    public async Task<Result<WorkflowAuthorizationCheckResponse>> CheckAuthorizationForContractAsync(
        int contractId,
        Guid taskId,
        string action,
        Guid actorUserId,
        CancellationToken cancellationToken)
    {
        if (contractId <= 0)
            return Result<WorkflowAuthorizationCheckResponse>.Failure(
                new Error("400", "Contract id must be a positive integer."));

        if (taskId == Guid.Empty)
            return Result<WorkflowAuthorizationCheckResponse>.Failure(
                new Error("400", "Task id is required."));

        if (actorUserId == Guid.Empty)
            return Result<WorkflowAuthorizationCheckResponse>.Failure(
                new Error("400", "Actor user id is required."));

        if (string.IsNullOrWhiteSpace(action))
            return Result<WorkflowAuthorizationCheckResponse>.Failure(
                new Error("400", "Action is required."));

        var workflowReference = await _contractRepository.GetWorkflowReferenceAsync(
            contractId,
            cancellationToken);

        if (workflowReference is null)
            return Result<WorkflowAuthorizationCheckResponse>.Failure(
                new Error("404", $"Employment contract '{contractId}' was not found."));

        if (workflowReference.WorkflowInstanceId is not Guid workflowInstanceId ||
            workflowInstanceId == Guid.Empty)
            return Result<WorkflowAuthorizationCheckResponse>.Failure(
                new Error("409", "The employment contract does not have an associated workflow instance."));

        var request = new CheckWorkflowAuthorizationRequest
        {
            TaskId = taskId,
            Action = action.Trim(),
            ActorUserId = actorUserId
        };

        var authorization = await _workflowEngineGateway.CheckAuthorizationAsync(
            workflowInstanceId,
            request,
            cancellationToken);

        return Result<WorkflowAuthorizationCheckResponse>.Success(authorization);
    }

    public async Task<Result> ExecuteActionForContractAsync(
        int contractId,
        Guid taskId,
        string action,
        Guid actorUserId,
        int? rejectionReasonId,
        string? otherReasonText,
        CancellationToken cancellationToken,
        Guid? actionRequestId = null)
    {
        if (contractId <= 0)
            return Result.Failure(new Error("400", "Contract id must be a positive integer."));

        if (taskId == Guid.Empty)
            return Result.Failure(new Error("400", "Task id is required."));

        if (actorUserId == Guid.Empty)
            return Result.Failure(new Error("400", "Actor user id is required."));

        if (string.IsNullOrWhiteSpace(action))
            return Result.Failure(new Error("400", "Action is required."));

        var normalizedAction = action.Trim();
        if (normalizedAction.Equals("Approve", StringComparison.OrdinalIgnoreCase))
            normalizedAction = "Approve";
        else if (normalizedAction.Equals("Reject", StringComparison.OrdinalIgnoreCase))
            normalizedAction = "Reject";
        else
            return Result.Failure(new Error("400", "Only Approve and Reject actions are supported."));

        if (normalizedAction == "Approve" &&
            (rejectionReasonId.HasValue || !string.IsNullOrWhiteSpace(otherReasonText)))
            return Result.Failure(new Error("400", "A rejection reason can only be supplied for Reject actions."));

        if (normalizedAction == "Reject" && (!rejectionReasonId.HasValue || rejectionReasonId.Value <= 0))
            return Result.Failure(new Error("400", "A valid rejection reason is required for Reject actions."));

        var workflowReference = await _contractRepository.GetWorkflowReferenceAsync(
            contractId,
            cancellationToken);

        if (workflowReference is null)
            return Result.Failure(
                new Error("404", $"Employment contract '{contractId}' was not found."));

        if (workflowReference.WorkflowInstanceId is not Guid workflowInstanceId ||
            workflowInstanceId == Guid.Empty)
            return Result.Failure(
                new Error("409", "The employment contract does not have an associated workflow instance."));

        if (normalizedAction == "Approve" && !actionRequestId.HasValue)
            return Result.Failure(new Error("400", "ActionRequestId is required for Approve retries."));

        Guid requestId;
        var hasPendingRejection = false;

        if (normalizedAction == "Reject")
        {
            if (_contractRejectionRepository is null)
                return Result.Failure(new Error("503", "Contract rejection persistence is not configured."));

            Guid? existingRequestId;
            try
            {
                existingRequestId = await _contractRejectionRepository.GetExistingActionRequestIdAsync(
                    contractId,
                    workflowInstanceId,
                    taskId,
                    actorUserId,
                    rejectionReasonId!.Value,
                    otherReasonText,
                    cancellationToken);
            }
            catch (InvalidOperationException exception)
            {
                return Result.Failure(new Error("409", exception.Message));
            }

            if (existingRequestId.HasValue && actionRequestId.HasValue &&
                existingRequestId.Value != actionRequestId.Value)
                return Result.Failure(new Error("409", "ActionRequestId does not match the existing pending rejection request."));

            hasPendingRejection = existingRequestId.HasValue;
            requestId = existingRequestId ?? actionRequestId ?? Guid.NewGuid();

            // A retry with an existing pending record must reach WorkflowEngine with
            // the same ActionRequestId even though the task may already be rejected there.
            if (!hasPendingRejection)
            {
                var authorization = await _workflowEngineGateway.CheckAuthorizationAsync(
                    workflowInstanceId,
                    new CheckWorkflowAuthorizationRequest
                    {
                        TaskId = taskId,
                        Action = normalizedAction,
                        ActorUserId = actorUserId
                    },
                    cancellationToken);

                if (!authorization.IsAllowed)
                    return Result.Failure(new Error(
                        "403",
                        string.IsNullOrWhiteSpace(authorization.Message)
                            ? "The actor is not authorized to execute this workflow action."
                            : authorization.Message));
            }

            if (!hasPendingRejection)
            {
                requestId = await _contractRejectionRepository.CreatePendingAsync(
                    contractId,
                    rejectionReasonId!.Value,
                    otherReasonText,
                    workflowInstanceId,
                    taskId,
                    actorUserId,
                    requestId,
                    cancellationToken);
            }
        }
        else
        {
            requestId = actionRequestId!.Value;

            var authorization = await _workflowEngineGateway.CheckAuthorizationAsync(
                workflowInstanceId,
                new CheckWorkflowAuthorizationRequest
                {
                    TaskId = taskId,
                    Action = normalizedAction,
                    ActorUserId = actorUserId
                },
                cancellationToken);

            if (!authorization.IsAllowed)
                return Result.Failure(new Error(
                    "403",
                    string.IsNullOrWhiteSpace(authorization.Message)
                        ? "The actor is not authorized to execute this workflow action."
                        : authorization.Message));
        }

        var request = new ExecuteWorkflowActionRequest
        {
            ActionRequestId = requestId,
            TaskId = taskId,
            Action = normalizedAction,
            ActorUserId = actorUserId
        };

        // WorkflowEngine remains authoritative for task assignment, current task status,
        // and transition validity. Its durable ActionRequestId ledger makes retries safe.
        await _workflowEngineGateway.ExecuteActionAsync(
            workflowInstanceId,
            request,
            cancellationToken);

        return Result.Success();
    }

    public async Task<Result<Guid>> StartForDraftContractAsync(
        int contractId,
        CancellationToken cancellationToken)
    {
        if (contractId <= 0)
            return Result<Guid>.Failure(
                new Error("400", "Contract id must be a positive integer."));

        var contract = await _contractRepository.GetForWorkflowStartAsync(
            contractId,
            cancellationToken);

        if (contract is null)
            return Result<Guid>.Failure(
                new Error("404", $"Employment contract '{contractId}' was not found."));

        if (contract.WorkflowInstanceId is Guid existingWorkflowInstanceId)
        {
            if (contract.Status == EmploymentContractStatus.Draft)
            {
                var repaired = await _contractRepository.TrySetWorkflowInstanceIdAsync(
                    contractId,
                    existingWorkflowInstanceId,
                    cancellationToken);

                if (repaired)
                    return Result<Guid>.Success(existingWorkflowInstanceId);

                var reloadedContract = await _contractRepository.GetForWorkflowStartAsync(
                    contractId,
                    cancellationToken);

                if (reloadedContract?.WorkflowInstanceId == existingWorkflowInstanceId &&
                    reloadedContract.Status != EmploymentContractStatus.Draft)
                    return Result<Guid>.Success(existingWorkflowInstanceId);

                return Result<Guid>.Failure(
                    new Error("409", "The existing workflow instance could not be reconciled with the contract status."));
            }

            return Result<Guid>.Success(existingWorkflowInstanceId);
        }

        if (contract.Status != EmploymentContractStatus.Draft)
            return Result<Guid>.Failure(
                new Error("409", "Only a draft employment contract without an existing workflow can be submitted."));

        var businessReference = contract.Id.ToString(CultureInfo.InvariantCulture);
        var idempotencyKey = $"employment-contract:{businessReference}:workflow-start:v1";

        var request = new StartContractWorkflowRequest
        {
            WorkflowDefinitionCode = WorkflowDefinitionCode,
            BusinessType = BusinessType,
            BusinessReference = businessReference,
            CorrelationId = $"employment-contract:{businessReference}:workflow-start-correlation:v1",
            IdempotencyKey = idempotencyKey,
            ContractSchemaVersion = ContractSchemaVersion
        };

        // Stable idempotency protects retries if WorkflowEngine accepted the request
        // but SinaHRM failed before persisting the returned instance id.
        var workflowInstanceId = await _workflowEngineGateway.StartAsync(
            request,
            cancellationToken);

        if (workflowInstanceId == Guid.Empty)
            throw new InvalidOperationException("WorkflowEngine returned an empty workflow instance id.");

        var persisted = await _contractRepository.TrySetWorkflowInstanceIdAsync(
            contractId,
            workflowInstanceId,
            cancellationToken);

        if (persisted)
            return Result<Guid>.Success(workflowInstanceId);

        // Another caller may have completed the same idempotent request concurrently.
        var latest = await _contractRepository.GetForWorkflowStartAsync(
            contractId,
            cancellationToken);

        if (latest?.WorkflowInstanceId == workflowInstanceId)
            return Result<Guid>.Success(workflowInstanceId);

        return Result<Guid>.Failure(
            new Error(
                "409",
                "WorkflowEngine started the workflow, but SinaHRM could not associate that instance with the contract. Retry with the same idempotency key or reconcile the contract."));
    }
}