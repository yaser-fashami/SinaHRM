using Microsoft.EntityFrameworkCore;
using SinaHRM.Application.Abstractions.Persistence;
using SinaHRM.Application.Integrations.WorkflowEngine.Contracts;
using SinaHRM.Domain.Entities;
using SinaHRM.Domain.Enums;

namespace SinaHRM.Infrastracture.Data.Sql.Repositories;

public sealed class WorkflowInboxRepository : IWorkflowInboxRepository
{
    private readonly SinaHRMDbContext _dbContext;
    public WorkflowInboxRepository(SinaHRMDbContext dbContext) => _dbContext = dbContext;

    public async Task<WorkflowInboxRecordOutcome> RecordAsync(WorkflowInboxMessage message, CancellationToken cancellationToken)
    {
        var existing = await FindByEventIdAsync(message.EventId, cancellationToken);
        if (existing is not null) return ComparePayload(existing, message);
        await _dbContext.WorkflowInboxMessages.AddAsync(message, cancellationToken);
        try { await _dbContext.SaveChangesAsync(cancellationToken); return WorkflowInboxRecordOutcome.Accepted; }
        catch (DbUpdateException)
        {
            _dbContext.Entry(message).State = EntityState.Detached;
            existing = await FindByEventIdAsync(message.EventId, cancellationToken);
            if (existing is null) throw;
            return ComparePayload(existing, message);
        }
    }

    public async Task<IReadOnlyList<WorkflowInboxMessage>> ClaimBatchAsync(int batchSize, DateTimeOffset nowUtc, DateTimeOffset leaseExpiresAtUtc, int maxAttempts, CancellationToken cancellationToken)
    {
        ValidateClaimArguments(batchSize, nowUtc, leaseExpiresAtUtc, maxAttempts);
        return await _dbContext.WorkflowInboxMessages.FromSqlInterpolated($"""
            ;WITH [Candidates] AS
            (
                SELECT TOP ({batchSize}) *
                FROM [Integration].[WorkflowInboxMessages] WITH (UPDLOCK, READPAST, READCOMMITTEDLOCK)
                WHERE (([Status] = N'Pending' AND [NextAttemptAtUtc] <= {nowUtc})
                    OR ([Status] = N'Processing' AND [LeaseExpiresAtUtc] <= {nowUtc}))
                    AND [AttemptCount] < {maxAttempts}
                ORDER BY CASE WHEN [Status] = N'Pending' THEN [NextAttemptAtUtc] ELSE [LeaseExpiresAtUtc] END, [ReceivedAtUtc], [Id]
            )
            UPDATE [Candidates]
            SET [Status] = N'Processing', [LeaseToken] = NEWID(), [LeaseExpiresAtUtc] = {leaseExpiresAtUtc},
                [AttemptCount] = CASE WHEN [Status] = N'Pending' THEN [AttemptCount] + 1 ELSE [AttemptCount] END,
                [TotalAttemptCount] = CASE WHEN [Status] = N'Pending' THEN [TotalAttemptCount] + 1 ELSE [TotalAttemptCount] END,
                [LastAttemptAtUtc] = CASE WHEN [Status] = N'Pending' THEN {nowUtc} ELSE [LastAttemptAtUtc] END
            OUTPUT inserted.*;
            """).AsNoTracking().ToListAsync(cancellationToken);
    }

    public async Task<bool> MarkProcessedAsync(Guid eventId, Guid leaseToken, DateTimeOffset processedAtUtc, CancellationToken cancellationToken)
    {
        ValidateLease(eventId, leaseToken, processedAtUtc);
        var affected = await _dbContext.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE [Integration].[WorkflowInboxMessages]
            SET [Status] = N'Processed', [ProcessedAtUtc] = {processedAtUtc}, [LeaseToken] = NULL, [LeaseExpiresAtUtc] = NULL, [LastError] = NULL
            WHERE [EventId] = {eventId} AND [LeaseToken] = {leaseToken} AND [Status] = N'Processing' AND [LeaseExpiresAtUtc] > SYSUTCDATETIME();
            """, cancellationToken);
        return affected == 1;
    }

    public async Task<bool> ScheduleRetryAsync(Guid eventId, Guid leaseToken, DateTimeOffset nextAttemptAtUtc, string error, int maxAttempts, CancellationToken cancellationToken)
    {
        ValidateLease(eventId, leaseToken, nextAttemptAtUtc);
        if (maxAttempts <= 0) throw new ArgumentOutOfRangeException(nameof(maxAttempts));
        var safeError = NormalizeError(error);
        var affected = await _dbContext.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE [Integration].[WorkflowInboxMessages]
            SET [Status] = CASE WHEN [AttemptCount] >= {maxAttempts} THEN N'DeadLetter' ELSE N'Pending' END,
                [NextAttemptAtUtc] = {nextAttemptAtUtc}, [LastError] = {safeError},
                [DeadLetterAtUtc] = CASE WHEN [AttemptCount] >= {maxAttempts} THEN SYSUTCDATETIME() ELSE [DeadLetterAtUtc] END,
                [LeaseToken] = NULL, [LeaseExpiresAtUtc] = NULL
            WHERE [EventId] = {eventId} AND [LeaseToken] = {leaseToken} AND [Status] = N'Processing' AND [LeaseExpiresAtUtc] > SYSUTCDATETIME();
            """, cancellationToken);
        return affected == 1;
    }

    public async Task<bool> MoveToDeadLetterAsync(Guid eventId, Guid leaseToken, string error, CancellationToken cancellationToken)
    {
        ValidateIds(eventId, leaseToken);
        var safeError = NormalizeError(error);
        var affected = await _dbContext.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE [Integration].[WorkflowInboxMessages]
            SET [Status] = N'DeadLetter', [LastError] = {safeError}, [DeadLetterAtUtc] = SYSUTCDATETIME(),
                [LeaseToken] = NULL, [LeaseExpiresAtUtc] = NULL
            WHERE [EventId] = {eventId} AND [LeaseToken] = {leaseToken} AND [Status] = N'Processing' AND [LeaseExpiresAtUtc] > SYSUTCDATETIME();
            """, cancellationToken);
        return affected == 1;
    }

    public async Task<WorkflowInboxRejectionOutcome> ProcessRejectionAsync(
        int contractId,
        Guid workflowInstanceId,
        DateTimeOffset rejectedAtUtc,
        Guid rejectedByUserId,
        Guid eventId,
        Guid leaseToken,
        DateTimeOffset processedAtUtc,
        CancellationToken cancellationToken)
    {
        if (contractId <= 0) throw new ArgumentOutOfRangeException(nameof(contractId));
        if (workflowInstanceId == Guid.Empty) throw new ArgumentException("WorkflowInstanceId is required.", nameof(workflowInstanceId));
        if (rejectedByUserId == Guid.Empty) throw new ArgumentException("RejectedByUserId is required.", nameof(rejectedByUserId));
        ValidateLease(eventId, leaseToken, processedAtUtc);
        EnsureUtc(rejectedAtUtc, nameof(rejectedAtUtc));

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);

        var contract = await _dbContext.EmploymentContracts
            .AsNoTracking()
            .Where(x => x.Id == contractId && !x.IsDelete)
            .Select(x => new { x.WorkflowInstanceId, x.Status })
            .SingleOrDefaultAsync(cancellationToken);

        var rejection = await _dbContext.EmploymentContractRejections
            .AsNoTracking()
            .Include(x => x.RejectionReason)
            .SingleOrDefaultAsync(x => x.EmploymentContractId == contractId, cancellationToken);

        var validPendingRejection = contract is not null
            && contract.WorkflowInstanceId == workflowInstanceId
            && contract.Status is (EmploymentContractStatus.InWorkflow or EmploymentContractStatus.PendingSignature)
            && rejection is not null
            && rejection.WorkflowInstanceId == workflowInstanceId
            && rejection.RejectedAtUtc is null
            && rejection.RejectedByUserId is null
            && rejection.RejectionReason.IsActive
            && (rejection.RejectionReason.IsOther
                ? !string.IsNullOrWhiteSpace(rejection.OtherReasonText)
                : rejection.OtherReasonText is null);

        if (!validPendingRejection)
        {
            if (contract is not null
                && contract.WorkflowInstanceId == workflowInstanceId
                && contract.Status is (EmploymentContractStatus.Signed or EmploymentContractStatus.Active))
            {
                var ignoredCompletionConflict = await MarkRejectionInboxProcessedAsync(
                    eventId, leaseToken, processedAtUtc, cancellationToken) == 1;
                if (!ignoredCompletionConflict)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return WorkflowInboxRejectionOutcome.LeaseLost;
                }
                await transaction.CommitAsync(cancellationToken);
                return WorkflowInboxRejectionOutcome.AlreadyRejected;
            }

            if (contract is not null
                && contract.WorkflowInstanceId == workflowInstanceId
                && contract.Status == EmploymentContractStatus.Rejected
                && rejection is not null
                && rejection.WorkflowInstanceId == workflowInstanceId
                && rejection.RejectedAtUtc is not null
                && rejection.RejectedByUserId is not null)
            {
                var alreadyProcessed = await MarkRejectionInboxProcessedAsync(
                    eventId, leaseToken, processedAtUtc, cancellationToken) == 1;
                if (!alreadyProcessed)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return WorkflowInboxRejectionOutcome.LeaseLost;
                }
                await transaction.CommitAsync(cancellationToken);
                return WorkflowInboxRejectionOutcome.AlreadyRejected;
            }

            var deadLettered = await MarkRejectionInboxDeadLetterAsync(
                eventId, leaseToken, "No matching valid pending contract rejection was found.", processedAtUtc, cancellationToken);
            if (deadLettered != 1)
            {
                await transaction.RollbackAsync(cancellationToken);
                return WorkflowInboxRejectionOutcome.LeaseLost;
            }
            await transaction.CommitAsync(cancellationToken);
            return WorkflowInboxRejectionOutcome.InvalidContractState;
        }

        var rejectionUpdated = await _dbContext.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE [Contract].[EmploymentContractRejections]
            SET [RejectedAtUtc] = {rejectedAtUtc}, [RejectedByUserId] = {rejectedByUserId},
                [ModifiedAt] = {processedAtUtc}
            WHERE [EmploymentContractId] = {contractId}
                AND [WorkflowInstanceId] = {workflowInstanceId}
                AND [RejectedAtUtc] IS NULL
                AND [RejectedByUserId] IS NULL;
            """, cancellationToken);

        if (rejectionUpdated != 1)
        {
            await transaction.RollbackAsync(cancellationToken);
            return WorkflowInboxRejectionOutcome.LeaseLost;
        }

        var contractUpdated = await _dbContext.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE [Contract].[EmploymentContracts]
            SET [Status] = N'Rejected'
            WHERE [Id] = {contractId}
                AND [WorkflowInstanceId] = {workflowInstanceId}
                AND [Status] IN (N'InWorkflow', N'PendingSignature')
                AND [IsDelete] = 0;
            """, cancellationToken);

        if (contractUpdated != 1)
        {
            await transaction.RollbackAsync(cancellationToken);
            return WorkflowInboxRejectionOutcome.LeaseLost;
        }

        var processed = await MarkRejectionInboxProcessedAsync(eventId, leaseToken, processedAtUtc, cancellationToken) == 1;
        if (!processed)
        {
            await transaction.RollbackAsync(cancellationToken);
            return WorkflowInboxRejectionOutcome.LeaseLost;
        }

        await transaction.CommitAsync(cancellationToken);
        return WorkflowInboxRejectionOutcome.Processed;
    }

    private Task<int> MarkRejectionInboxProcessedAsync(
        Guid eventId, Guid leaseToken, DateTimeOffset processedAtUtc, CancellationToken cancellationToken)
        => _dbContext.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE [Integration].[WorkflowInboxMessages]
            SET [Status] = N'Processed', [ProcessedAtUtc] = {processedAtUtc},
                [LeaseToken] = NULL, [LeaseExpiresAtUtc] = NULL, [LastError] = NULL
            WHERE [EventId] = {eventId} AND [LeaseToken] = {leaseToken}
                AND [Status] = N'Processing' AND [LeaseExpiresAtUtc] > SYSUTCDATETIME();
            """, cancellationToken);

    private Task<int> MarkRejectionInboxDeadLetterAsync(
        Guid eventId, Guid leaseToken, string error, DateTimeOffset deadLetterAtUtc, CancellationToken cancellationToken)
        => _dbContext.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE [Integration].[WorkflowInboxMessages]
            SET [Status] = N'DeadLetter', [LastError] = {error}, [DeadLetterAtUtc] = {deadLetterAtUtc},
                [LeaseToken] = NULL, [LeaseExpiresAtUtc] = NULL
            WHERE [EventId] = {eventId} AND [LeaseToken] = {leaseToken}
                AND [Status] = N'Processing' AND [LeaseExpiresAtUtc] > SYSUTCDATETIME();
            """, cancellationToken);

    public async Task<WorkflowInboxStageChangeOutcome> ProcessStageChangeAsync(
        int contractId,
        Guid workflowInstanceId,
        string currentNodeCode,
        Guid eventId,
        Guid leaseToken,
        DateTimeOffset processedAtUtc,
        CancellationToken cancellationToken)
    {
        if (contractId <= 0) throw new ArgumentOutOfRangeException(nameof(contractId));
        if (workflowInstanceId == Guid.Empty) throw new ArgumentException("WorkflowInstanceId is required.", nameof(workflowInstanceId));
        ArgumentException.ThrowIfNullOrWhiteSpace(currentNodeCode);
        if (currentNodeCode.Length > 100) throw new ArgumentOutOfRangeException(nameof(currentNodeCode));
        ValidateLease(eventId, leaseToken, processedAtUtc);

        if (currentNodeCode is not ("MANAGER_APPROVAL" or "CEO_APPROVAL" or "SIGN"))
        {
            var invalidStage = await MoveToDeadLetterAsync(
                eventId, leaseToken, "Workflow stage code is not part of the EmploymentContract approval workflow.", cancellationToken);
            return invalidStage
                ? WorkflowInboxStageChangeOutcome.InvalidContractState
                : WorkflowInboxStageChangeOutcome.LeaseLost;
        }

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);

        var contract = await _dbContext.EmploymentContracts
            .AsNoTracking()
            .Where(x => x.Id == contractId && !x.IsDelete)
            .Select(x => new { x.WorkflowInstanceId, x.Status })
            .SingleOrDefaultAsync(cancellationToken);

        if (contract is not null &&
            contract.Status == EmploymentContractStatus.Draft &&
            contract.WorkflowInstanceId is null)
        {
            // WorkflowEngine may publish the first stage immediately after Start.
            // Keep the Inbox message retryable until SinaHRM persists the returned instance id.
            throw new InvalidOperationException(
                "Workflow instance association has not yet been persisted on the employment contract.");
        }

        if (contract is null || contract.WorkflowInstanceId != workflowInstanceId)
        {
            var deadLettered = await MarkRejectionInboxDeadLetterAsync(
                eventId, leaseToken, contract is null
                    ? "Employment contract was not found."
                    : "WorkflowInstanceId does not match the employment contract.",
                processedAtUtc, cancellationToken);
            if (deadLettered != 1)
            {
                await transaction.RollbackAsync(cancellationToken);
                return WorkflowInboxStageChangeOutcome.LeaseLost;
            }
            await transaction.CommitAsync(cancellationToken);
            return WorkflowInboxStageChangeOutcome.InvalidContractState;
        }

        if (contract.Status is EmploymentContractStatus.Rejected
            or EmploymentContractStatus.Signed
            or EmploymentContractStatus.Active
            or EmploymentContractStatus.Cancelled
            or EmploymentContractStatus.Expired
            or EmploymentContractStatus.PendingSignature)
        {
            var staleProcessed = await MarkRejectionInboxProcessedAsync(
                eventId, leaseToken, processedAtUtc, cancellationToken) == 1;
            if (!staleProcessed)
            {
                await transaction.RollbackAsync(cancellationToken);
                return WorkflowInboxStageChangeOutcome.LeaseLost;
            }
            await transaction.CommitAsync(cancellationToken);
            return WorkflowInboxStageChangeOutcome.AlreadyAdvanced;
        }

        if (contract.Status != EmploymentContractStatus.InWorkflow)
        {
            var deadLettered = await MarkRejectionInboxDeadLetterAsync(
                eventId, leaseToken, "Employment contract is not in InWorkflow state.",
                processedAtUtc, cancellationToken);
            if (deadLettered != 1)
            {
                await transaction.RollbackAsync(cancellationToken);
                return WorkflowInboxStageChangeOutcome.LeaseLost;
            }
            await transaction.CommitAsync(cancellationToken);
            return WorkflowInboxStageChangeOutcome.InvalidContractState;
        }

        if (string.Equals(currentNodeCode, "SIGN", StringComparison.Ordinal))
        {
            var changed = await _dbContext.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE [Contract].[EmploymentContracts]
                SET [Status] = N'PendingSignature'
                WHERE [Id] = {contractId}
                    AND [WorkflowInstanceId] = {workflowInstanceId}
                    AND [Status] = N'InWorkflow'
                    AND [IsDelete] = 0;
                """, cancellationToken);

            if (changed != 1)
            {
                await transaction.RollbackAsync(cancellationToken);
                return WorkflowInboxStageChangeOutcome.LeaseLost;
            }
        }

        var processed = await MarkRejectionInboxProcessedAsync(
            eventId, leaseToken, processedAtUtc, cancellationToken) == 1;
        if (!processed)
        {
            await transaction.RollbackAsync(cancellationToken);
            return WorkflowInboxStageChangeOutcome.LeaseLost;
        }

        await transaction.CommitAsync(cancellationToken);
        return WorkflowInboxStageChangeOutcome.Processed;
    }

    public async Task<WorkflowInboxCompletionOutcome> ProcessCompletionAsync(
        int contractId,
        Guid workflowInstanceId,
        DateTimeOffset completedAtUtc,
        Guid eventId,
        Guid leaseToken,
        DateTimeOffset processedAtUtc,
        CancellationToken cancellationToken)
    {
        if (contractId <= 0) throw new ArgumentOutOfRangeException(nameof(contractId));
        if (workflowInstanceId == Guid.Empty) throw new ArgumentException("WorkflowInstanceId is required.", nameof(workflowInstanceId));
        ValidateLease(eventId, leaseToken, processedAtUtc);
        EnsureUtc(completedAtUtc, nameof(completedAtUtc));

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);

        var changed = await _dbContext.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE [Contract].[EmploymentContracts]
            SET [Status] = N'Signed', [SignatureCompletedAtUtc] = {completedAtUtc}
            WHERE [Id] = {contractId}
                AND [WorkflowInstanceId] = {workflowInstanceId}
                AND [Status] = N'PendingSignature'
                AND [SignatureCompletedAtUtc] IS NULL
                AND [IsDelete] = 0;
            """, cancellationToken);

        var outcome = WorkflowInboxCompletionOutcome.Processed;
        if (changed == 0)
        {
            var contract = await _dbContext.EmploymentContracts
                .AsNoTracking()
                .Where(x => x.Id == contractId && !x.IsDelete)
                .Select(x => new { x.WorkflowInstanceId, x.Status, x.SignatureCompletedAtUtc })
                .SingleOrDefaultAsync(cancellationToken);

            if (contract is not null &&
                contract.WorkflowInstanceId == workflowInstanceId &&
                (contract.Status == EmploymentContractStatus.Rejected ||
                 (contract.SignatureCompletedAtUtc is not null &&
                  (contract.Status == EmploymentContractStatus.Signed || contract.Status == EmploymentContractStatus.Active))))
            {
                // A different terminal outcome already won for this contract. Preserve first-wins semantics.
                outcome = WorkflowInboxCompletionOutcome.AlreadyCompleted;
            }
            else
            {
                var deadLetterError = contract is null
                    ? "Employment contract was not found."
                    : contract.WorkflowInstanceId != workflowInstanceId
                        ? "WorkflowInstanceId does not match the employment contract."
                        : "Employment contract is not in PendingSignature state.";

                var deadLettered = await _dbContext.Database.ExecuteSqlInterpolatedAsync($"""
                    UPDATE [Integration].[WorkflowInboxMessages]
                    SET [Status] = N'DeadLetter', [LastError] = {deadLetterError},
                        [DeadLetterAtUtc] = {processedAtUtc}, [LeaseToken] = NULL, [LeaseExpiresAtUtc] = NULL
                    WHERE [EventId] = {eventId} AND [LeaseToken] = {leaseToken}
                        AND [Status] = N'Processing' AND [LeaseExpiresAtUtc] > SYSUTCDATETIME();
                    """, cancellationToken);

                if (deadLettered != 1)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return WorkflowInboxCompletionOutcome.LeaseLost;
                }

                await transaction.CommitAsync(cancellationToken);
                return WorkflowInboxCompletionOutcome.InvalidContractState;
            }
        }

        var processed = await _dbContext.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE [Integration].[WorkflowInboxMessages]
            SET [Status] = N'Processed', [ProcessedAtUtc] = {processedAtUtc},
                [LeaseToken] = NULL, [LeaseExpiresAtUtc] = NULL, [LastError] = NULL
            WHERE [EventId] = {eventId} AND [LeaseToken] = {leaseToken}
                AND [Status] = N'Processing' AND [LeaseExpiresAtUtc] > SYSUTCDATETIME();
            """, cancellationToken);

        if (processed != 1)
        {
            await transaction.RollbackAsync(cancellationToken);
            return WorkflowInboxCompletionOutcome.LeaseLost;
        }

        await transaction.CommitAsync(cancellationToken);
        return outcome;
    }

    public async Task<bool> ReplayDeadLetterAsync(Guid eventId, DateTimeOffset replayedAtUtc, CancellationToken cancellationToken)
    {
        if (eventId == Guid.Empty) throw new ArgumentException("EventId is required.", nameof(eventId));
        EnsureUtc(replayedAtUtc, nameof(replayedAtUtc));
        var affected = await _dbContext.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE [Integration].[WorkflowInboxMessages]
            SET [Status] = N'Pending', [AttemptCount] = 0, [NextAttemptAtUtc] = {replayedAtUtc},
                [LeaseToken] = NULL, [LeaseExpiresAtUtc] = NULL, [ProcessedAtUtc] = NULL
            WHERE [EventId] = {eventId} AND [Status] = N'DeadLetter';
            """, cancellationToken);
        return affected == 1;
    }

    public async Task<int> ReapExpiredLeasesAsync(int batchSize, int maxAttempts, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        if (batchSize <= 0) throw new ArgumentOutOfRangeException(nameof(batchSize));
        if (maxAttempts <= 0) throw new ArgumentOutOfRangeException(nameof(maxAttempts));
        EnsureUtc(nowUtc, nameof(nowUtc));
        return await _dbContext.Database.ExecuteSqlInterpolatedAsync($"""
            ;WITH [Candidates] AS
            (
                SELECT TOP ({batchSize}) *
                FROM [Integration].[WorkflowInboxMessages] WITH (UPDLOCK, READPAST, READCOMMITTEDLOCK)
                WHERE [Status] = N'Processing'
                    AND [LeaseExpiresAtUtc] <= {nowUtc}
                    AND [AttemptCount] >= {maxAttempts}
                ORDER BY [LeaseExpiresAtUtc], [ReceivedAtUtc], [Id]
            )
            UPDATE [Candidates]
            SET [Status] = N'DeadLetter',
                [DeadLetterAtUtc] = {nowUtc},
                [LastError] = N'Lease expired after reaching the maximum attempt count.',
                [LeaseToken] = NULL,
                [LeaseExpiresAtUtc] = NULL;
            """, cancellationToken);
    }

    private Task<WorkflowInboxMessage?> FindByEventIdAsync(Guid eventId, CancellationToken cancellationToken)
        => _dbContext.WorkflowInboxMessages.AsNoTracking().SingleOrDefaultAsync(x => x.EventId == eventId, cancellationToken);

    private static WorkflowInboxRecordOutcome ComparePayload(WorkflowInboxMessage existing, WorkflowInboxMessage incoming)
        => string.Equals(existing.EventType, incoming.EventType, StringComparison.Ordinal) &&
           string.Equals(existing.PayloadJson, incoming.PayloadJson, StringComparison.Ordinal)
            ? WorkflowInboxRecordOutcome.Duplicate
            : WorkflowInboxRecordOutcome.Conflict;

    private static void ValidateClaimArguments(int batchSize, DateTimeOffset nowUtc, DateTimeOffset leaseExpiresAtUtc, int maxAttempts)
    {
        if (batchSize <= 0) throw new ArgumentOutOfRangeException(nameof(batchSize));
        if (maxAttempts <= 0) throw new ArgumentOutOfRangeException(nameof(maxAttempts));
        EnsureUtc(nowUtc, nameof(nowUtc)); EnsureUtc(leaseExpiresAtUtc, nameof(leaseExpiresAtUtc));
        if (leaseExpiresAtUtc <= nowUtc) throw new ArgumentException("Lease expiration must be later than claim time.", nameof(leaseExpiresAtUtc));
    }

    private static void ValidateLease(Guid eventId, Guid leaseToken, DateTimeOffset timestamp)
    {
        ValidateIds(eventId, leaseToken); EnsureUtc(timestamp, nameof(timestamp));
    }

    private static void ValidateIds(Guid eventId, Guid leaseToken)
    {
        if (eventId == Guid.Empty) throw new ArgumentException("EventId is required.", nameof(eventId));
        if (leaseToken == Guid.Empty) throw new ArgumentException("LeaseToken is required.", nameof(leaseToken));
    }

    private static void EnsureUtc(DateTimeOffset value, string name)
    {
        if (value.Offset != TimeSpan.Zero) throw new ArgumentException("Timestamp must be UTC.", name);
    }

    private static string NormalizeError(string error)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        return error.Length <= 4000 ? error : error[..4000];
    }
}