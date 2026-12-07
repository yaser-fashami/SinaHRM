namespace SinaHRM.Application.Abstractions.Persistence;

public interface IContractRejectionRepository
{
    Task CreatePendingAsync(
        int contractId,
        int rejectionReasonId,
        string? otherReasonText,
        Guid workflowInstanceId,
        CancellationToken cancellationToken);
}