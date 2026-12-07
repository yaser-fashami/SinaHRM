using SinaHRM.Application.Abstractions.Persistence;

namespace SinaHRM.Application.ContractManagement.Services;

/// <summary>
/// Persists the reason selected by the user before the authorized WorkflowEngine Reject action.
/// This service does not execute workflow actions or accept an actor identity.
/// </summary>
public sealed class ContractRejectionService
{
    private readonly IContractRejectionRepository _repository;

    public ContractRejectionService(IContractRejectionRepository repository)
    {
        _repository = repository;
    }

    public Task RecordPendingAsync(
        int contractId,
        int rejectionReasonId,
        string? otherReasonText,
        Guid workflowInstanceId,
        CancellationToken cancellationToken = default)
    {
        if (contractId <= 0)
            throw new ArgumentOutOfRangeException(nameof(contractId));
        if (rejectionReasonId <= 0)
            throw new ArgumentOutOfRangeException(nameof(rejectionReasonId));
        if (workflowInstanceId == Guid.Empty)
            throw new ArgumentException("WorkflowInstanceId is required.", nameof(workflowInstanceId));

        return _repository.CreatePendingAsync(
            contractId, rejectionReasonId, otherReasonText, workflowInstanceId, cancellationToken);
    }
}