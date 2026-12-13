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

    public async Task<Guid?> GetExistingActionRequestIdAsync(
        int contractId,
        Guid workflowInstanceId,
        Guid workflowTaskId,
        Guid requestedByUserId,
        int rejectionReasonId,
        string? otherReasonText,
        CancellationToken cancellationToken)
    {
        if (contractId <= 0 || workflowInstanceId == Guid.Empty ||
            workflowTaskId == Guid.Empty || requestedByUserId == Guid.Empty ||
            rejectionReasonId <= 0)
            throw new ArgumentException("Valid contract, workflow, task, actor, and reason identifiers are required.");

        var normalizedOtherText = NormalizeOtherReasonText(otherReasonText);
        var existing = await _dbContext.EmploymentContractRejections
            .AsNoTracking()
            .SingleOrDefaultAsync(x => x.EmploymentContractId == contractId, cancellationToken);

        if (existing is null)
            return null;

        ValidateExistingRequest(
            existing,
            workflowInstanceId,
            workflowTaskId,
            requestedByUserId,
            rejectionReasonId,
            normalizedOtherText);

        return GetRequiredActionRequestId(existing);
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
        ValidateCreateArguments(
            contractId,
            rejectionReasonId,
            workflowInstanceId,
            workflowTaskId,
            requestedByUserId,
            actionRequestId);

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);

        var contract = await _dbContext.EmploymentContracts
            .AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == contractId && !x.IsDelete, cancellationToken);

        if (contract is null)
            throw new KeyNotFoundException($"Employment contract {contractId} was not found.");

        if (contract.WorkflowInstanceId != workflowInstanceId)
            throw new InvalidOperationException("WorkflowInstanceId does not match the employment contract.");

        // UPDLOCK + HOLDLOCK serializes creation attempts for the same contract,
        // including the no-row case. The unique index remains the final integrity guard.
        var existing = await _dbContext.EmploymentContractRejections
            .FromSqlInterpolated($"""
                SELECT *
                FROM [Contract].[EmploymentContractRejections] WITH (UPDLOCK, HOLDLOCK)
                WHERE [EmploymentContractId] = {contractId}
                """)
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);

        if (existing is not null)
        {
            ValidateExistingRequest(
                existing,
                workflowInstanceId,
                workflowTaskId,
                requestedByUserId,
                rejectionReasonId,
                NormalizeOtherReasonText(otherReasonText));

            var existingActionRequestId = GetRequiredActionRequestId(existing);

            // A concurrent first submission may have generated a different candidate ID.
            // The durable row is canonical; retries and concurrent duplicates reuse its ID.
            await transaction.CommitAsync(cancellationToken);
            return existingActionRequestId;
        }

        if (contract.Status is not (EmploymentContractStatus.InWorkflow or EmploymentContractStatus.PendingSignature))
            throw new InvalidOperationException("A rejection reason can only be recorded for a contract with an active workflow.");

        var reason = await _dbContext.ContractRejectionReasons
            .AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == rejectionReasonId && !x.IsDelete, cancellationToken);

        if (reason is null || !reason.IsActive)
            throw new InvalidOperationException("The selected rejection reason does not exist or is inactive.");

        var candidate = EmploymentContractRejection.CreatePending(
            contractId,
            reason,
            otherReasonText,
            workflowInstanceId,
            workflowTaskId,
            requestedByUserId,
            actionRequestId);

        await _dbContext.EmploymentContractRejections.AddAsync(candidate, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return actionRequestId;
    }

    private static void ValidateCreateArguments(
        int contractId,
        int rejectionReasonId,
        Guid workflowInstanceId,
        Guid workflowTaskId,
        Guid requestedByUserId,
        Guid actionRequestId)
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
    }

    private static void ValidateExistingRequest(
        EmploymentContractRejection existing,
        Guid workflowInstanceId,
        Guid workflowTaskId,
        Guid requestedByUserId,
        int rejectionReasonId,
        string? normalizedOtherText)
    {
        if (existing.WorkflowInstanceId != workflowInstanceId ||
            existing.WorkflowTaskId != workflowTaskId ||
            existing.RequestedByUserId != requestedByUserId)
            throw new InvalidOperationException(
                "A rejection record exists for a different workflow action and requires reconciliation.");

        if (existing.RejectionReasonId != rejectionReasonId ||
            !string.Equals(existing.OtherReasonText, normalizedOtherText, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "The rejection reason differs from the existing action request.");

        if (existing.RejectedAtUtc.HasValue != existing.RejectedByUserId.HasValue)
            throw new InvalidOperationException(
                "The existing rejection record has inconsistent completion metadata.");
    }

    private static Guid GetRequiredActionRequestId(EmploymentContractRejection existing)
    {
        if (existing.ActionRequestId is not Guid actionRequestId || actionRequestId == Guid.Empty)
            throw new InvalidOperationException(
                "A legacy rejection record has no ActionRequestId and requires reconciliation.");

        return actionRequestId;
    }

    private static string? NormalizeOtherReasonText(string? otherReasonText)
        => string.IsNullOrWhiteSpace(otherReasonText) ? null : otherReasonText.Trim();
}
