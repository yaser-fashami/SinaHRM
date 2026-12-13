namespace SinaHRM.Application.Abstractions.Persistence;

public interface IContractRejectionRepository
{
    Task<Guid?> GetExistingActionRequestIdAsync(
        int contractId,
        Guid workflowInstanceId,
        Guid workflowTaskId,
        Guid requestedByUserId,
        int rejectionReasonId,
        string? otherReasonText,
        CancellationToken cancellationToken);

    Task<Guid> CreatePendingAsync(
        int contractId,
        int rejectionReasonId,
        string? otherReasonText,
        Guid workflowInstanceId,
        Guid workflowTaskId,
        Guid requestedByUserId,
        Guid actionRequestId,
        CancellationToken cancellationToken);
}
