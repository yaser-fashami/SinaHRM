using SinaHRM.Application.Abstractions.Persistence;

namespace SinaHRM.Application.ContractManagement.Services;

/// <summary>
/// Persists the reason selected by the user before the authorized WorkflowEngine Reject action.
/// This service does not execute workflow actions or accept an unauthenticated actor identity.
/// </summary>
public sealed class ContractRejectionService
{
    private readonly IContractRejectionRepository _repository;

    public ContractRejectionService(IContractRejectionRepository repository)
    {
        _repository = repository;
    }

    public Task<Guid> RecordPendingAsync(
        int contractId,
        int rejectionReasonId,
        string? otherReasonText,
        Guid workflowInstanceId,
        Guid workflowTaskId,
        Guid requestedByUserId,
        Guid actionRequestId,
        CancellationToken cancellationToken = default)
    {
        if (contractId <= 0)
            throw new ArgumentOutOfRangeException(nameof(contractId));
        if (rejectionReasonId <= 0)
            throw new ArgumentOutOfRangeException(nameof(rejectionReasonId));
        if (workflowInstanceId == Guid.Empty)
            throw new ArgumentException("WorkflowInstanceId is required.", nameof(workflowInstanceId));
        if (workflowTaskId == Guid.Empty)
            throw new ArgumentException("WorkflowTaskId is required.", nameof(workflowTaskId));
        if (requestedByUserId == Guid.Empty)
            throw new ArgumentException("RequestedByUserId is required.", nameof(requestedByUserId));
        if (actionRequestId == Guid.Empty)
            throw new ArgumentException("ActionRequestId is required.", nameof(actionRequestId));

        return _repository.CreatePendingAsync(
            contractId,
            rejectionReasonId,
            otherReasonText,
            workflowInstanceId,
            workflowTaskId,
            requestedByUserId,
            actionRequestId,
            cancellationToken);
    }
}
