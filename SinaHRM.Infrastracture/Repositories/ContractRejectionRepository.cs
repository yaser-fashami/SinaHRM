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
        var contract = await _dbContext.EmploymentContracts
            .AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == contractId && !x.IsDelete, cancellationToken);

        if (contract is null)
            throw new KeyNotFoundException($"Employment contract {contractId} was not found.");
        if (contract.Status is not (EmploymentContractStatus.Draft or EmploymentContractStatus.PendingSignature))
            throw new InvalidOperationException("A rejection reason can only be recorded for a contract with an active workflow.");
        if (contract.WorkflowInstanceId != workflowInstanceId)
            throw new InvalidOperationException("WorkflowInstanceId does not match the employment contract.");

        var reason = await _dbContext.ContractRejectionReasons
            .AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == rejectionReasonId && !x.IsDelete, cancellationToken);

        if (reason is null || !reason.IsActive)
            throw new InvalidOperationException("The selected rejection reason does not exist or is inactive.");

        var rejection = EmploymentContractRejection.CreatePending(
            contractId, reason, otherReasonText, workflowInstanceId);

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
        var existing = await _dbContext.EmploymentContractRejections
            .AnyAsync(x => x.EmploymentContractId == contractId, cancellationToken);
        if (existing)
            throw new InvalidOperationException("A rejection reason has already been recorded for this contract.");

        await _dbContext.EmploymentContractRejections.AddAsync(rejection, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}