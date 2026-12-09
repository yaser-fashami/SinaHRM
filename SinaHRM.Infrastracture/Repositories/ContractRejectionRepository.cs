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

    public async Task CreatePendingAsync(
        int contractId,
        int rejectionReasonId,
        string? otherReasonText,
        Guid workflowInstanceId,
        CancellationToken cancellationToken)
    {
        if (contractId <= 0)
            throw new ArgumentOutOfRangeException(nameof(contractId));
        if (rejectionReasonId <= 0)
            throw new ArgumentOutOfRangeException(nameof(rejectionReasonId));
        if (workflowInstanceId == Guid.Empty)
            throw new ArgumentException("WorkflowInstanceId is required.", nameof(workflowInstanceId));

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
            contractId, reason, otherReasonText, workflowInstanceId);

        var existing = await _dbContext.EmploymentContractRejections
            .AsNoTracking()
            .SingleOrDefaultAsync(x => x.EmploymentContractId == contractId, cancellationToken);

        if (existing is not null)
        {
            if (existing.WorkflowInstanceId != workflowInstanceId)
                throw new InvalidOperationException("A rejection record already exists for a different workflow instance.");
            if (existing.RejectedAtUtc is not null || existing.RejectedByUserId is not null)
                throw new InvalidOperationException("A completed rejection record is immutable.");

            var modifiedAt = DateTimeOffset.UtcNow;
            var updated = await _dbContext.EmploymentContractRejections
                .Where(x => x.Id == existing.Id
                    && x.WorkflowInstanceId == workflowInstanceId
                    && x.RejectedAtUtc == null
                    && x.RejectedByUserId == null)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(x => x.RejectionReasonId, candidate.RejectionReasonId)
                    .SetProperty(x => x.OtherReasonText, candidate.OtherReasonText)
                    .SetProperty(x => x.ModifiedAt, modifiedAt), cancellationToken);

            if (updated != 1)
                throw new InvalidOperationException("The pending rejection record was changed concurrently.");
        }
        else
        {
            await _dbContext.EmploymentContractRejections.AddAsync(candidate, cancellationToken);
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }
}