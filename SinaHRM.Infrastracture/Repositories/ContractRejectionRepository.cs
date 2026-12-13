using Microsoft.EntityFrameworkCore;
using SinaHRM.Application.Abstractions.Persistence;
using SinaHRM.Domain.Entities;
using SinaHRM.Domain.Enums;

namespace SinaHRM.Infrastracture.Data.Sql.Repositories;

public sealed class ContractRejectionRepository : IContractRejectionRepository
{
    private readonly SinaHRMDbContext _dbContext;

    public ContractRejectionRepository(SinaHRMDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<Guid?> GetPendingActionRequestIdAsync(
        int contractId,
        Guid workflowInstanceId,
        Guid workflowTaskId,
        Guid requestedByUserId,
        CancellationToken cancellationToken)
    {
        if (contractId <= 0 || workflowInstanceId == Guid.Empty ||
            workflowTaskId == Guid.Empty || requestedByUserId == Guid.Empty)
            throw new ArgumentException("Valid contract, workflow, task, and actor identifiers are required.");

        var pending = await _dbContext.EmploymentContractRejections
            .AsNoTracking()
            .SingleOrDefaultAsync(x => x.EmploymentContractId == contractId &&
                                       x.WorkflowInstanceId == workflowInstanceId &&
                                       x.RejectedAtUtc == null &&
                                       x.RejectedByUserId == null,
                cancellationToken);

        if (pending is null)
            return null;

        if (pending.ActionRequestId is not Guid actionRequestId ||
            pending.WorkflowTaskId != workflowTaskId ||
            pending.RequestedByUserId != requestedByUserId)
            throw new InvalidOperationException(
                "A legacy or different pending rejection exists and requires reconciliation before retry.");

        return actionRequestId;
    }

    public async Task<Guid> CreatePendingAsync(
        int contractId,
        int rejectionReasonId,
        string? otherReasonText,
        Guid workflowInstanceId,
        Guid workflowTaskId,
        Guid requestedByUserId,
        Guid actionRequestId,
        CancellationToken cancellationToken)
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

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);

        var contract = await _dbContext.EmploymentContracts
            .AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == contractId && !x.IsDelete, cancellationToken);

        if (contract is null)
            throw new KeyNotFoundException($"Employment contract {contractId} was not found.");
        if (contract.Status is not (EmploymentContractStatus.InWorkflow or EmploymentContractStatus.PendingSignature))
            throw new InvalidOperationException("A rejection reason can only be recorded for a contract with an active workflow.");
        if (contract.WorkflowInstanceId != workflowInstanceId)
            throw new InvalidOperationException("WorkflowInstanceId does not match the employment contract.");

        var reason = await _dbContext.ContractRejectionReasons
            .AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == rejectionReasonId && !x.IsDelete, cancellationToken);

        if (reason is null || !reason.IsActive)
            throw new InvalidOperationException("The selected rejection reason does not exist or is inactive.");

        var candidate = EmploymentContractRejection.CreatePending(
            contractId, reason, otherReasonText, workflowInstanceId,
            workflowTaskId, requestedByUserId, actionRequestId);

        var existing = await _dbContext.EmploymentContractRejections
            .AsNoTracking()
            .SingleOrDefaultAsync(x => x.EmploymentContractId == contractId, cancellationToken);

        if (existing is not null)
        {
            if (existing.WorkflowInstanceId != workflowInstanceId)
                throw new InvalidOperationException("A rejection record already exists for a different workflow instance.");
            if (existing.ActionRequestId != actionRequestId ||
                existing.WorkflowTaskId != workflowTaskId ||
                existing.RequestedByUserId != requestedByUserId)
                throw new InvalidOperationException("A pending rejection exists for a different action request.");
            if (existing.RejectionReasonId != rejectionReasonId ||
                !string.Equals(existing.OtherReasonText, candidate.OtherReasonText, StringComparison.Ordinal))
                throw new InvalidOperationException("The same action request id cannot be reused with a different rejection reason.");
            if (existing.RejectedAtUtc is not null || existing.RejectedByUserId is not null)
                throw new InvalidOperationException("A completed rejection record is immutable.");

            // The matching pending record is already durable; do not rewrite its identity or timestamp.
        }
        else
        {
            await _dbContext.EmploymentContractRejections.AddAsync(candidate, cancellationToken);
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return actionRequestId;
    }
}