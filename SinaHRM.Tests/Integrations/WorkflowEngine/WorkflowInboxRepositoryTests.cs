using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SinaHRM.Application.Integrations.WorkflowEngine.Contracts;
using SinaHRM.Domain.Entities;
using SinaHRM.Domain.Enums;
using SinaHRM.Infrastracture;
using SinaHRM.Infrastracture.Data.Sql.Repositories;
using Xunit;

namespace SinaHRM.Tests.Integrations.WorkflowEngine;

public sealed class WorkflowInboxRepositoryTests
{
    [Fact]
    public async Task RecordAsync_FirstMessageWithEventId_ShouldReturnAccepted()
    {
        await using var database = await WorkflowInboxTestDatabase.CreateAsync();
        await using var dbContext = database.CreateDbContext();
        var repository = new WorkflowInboxRepository(dbContext);
        var message = CreateMessage(Guid.NewGuid(), """{"event":"completed"}""");

        var result = await repository.RecordAsync(message, CancellationToken.None);

        Assert.Equal(WorkflowInboxRecordOutcome.Accepted, result);
        Assert.Equal(1, await dbContext.WorkflowInboxMessages.CountAsync());
    }

    [Fact]
    public async Task RecordAsync_SameEventIdAndSamePayload_ShouldReturnDuplicate()
    {
        await using var database = await WorkflowInboxTestDatabase.CreateAsync();
        var eventId = Guid.NewGuid();
        const string payload = """{"event":"completed"}""";

        await using (var firstContext = database.CreateDbContext())
        {
            var firstRepository = new WorkflowInboxRepository(firstContext);
            var firstResult = await firstRepository.RecordAsync(
                CreateMessage(eventId, payload),
                CancellationToken.None);

            Assert.Equal(WorkflowInboxRecordOutcome.Accepted, firstResult);
        }

        await using (var secondContext = database.CreateDbContext())
        {
            var secondRepository = new WorkflowInboxRepository(secondContext);
            var duplicateResult = await secondRepository.RecordAsync(
                CreateMessage(eventId, payload),
                CancellationToken.None);

            Assert.Equal(WorkflowInboxRecordOutcome.Duplicate, duplicateResult);
            Assert.Equal(1, await secondContext.WorkflowInboxMessages.CountAsync());
        }
    }

    [Fact]
    public async Task RecordAsync_SameEventIdAndDifferentPayload_ShouldReturnConflict()
    {
        await using var database = await WorkflowInboxTestDatabase.CreateAsync();
        var eventId = Guid.NewGuid();

        await using (var firstContext = database.CreateDbContext())
        {
            var repository = new WorkflowInboxRepository(firstContext);
            await repository.RecordAsync(
                CreateMessage(eventId, """{"event":"completed"}"""),
                CancellationToken.None);
        }

        await using (var secondContext = database.CreateDbContext())
        {
            var repository = new WorkflowInboxRepository(secondContext);
            var result = await repository.RecordAsync(
                CreateMessage(eventId, """{"event":"cancelled"}"""),
                CancellationToken.None);

            Assert.Equal(WorkflowInboxRecordOutcome.Conflict, result);
            Assert.Equal(1, await secondContext.WorkflowInboxMessages.CountAsync());
        }
    }

    [Fact]
    public async Task RecordAsync_ConcurrentInsertBetweenReadAndSave_ShouldReturnDuplicate()
    {
        await using var database = await WorkflowInboxTestDatabase.CreateAsync();
        var eventId = Guid.NewGuid();
        const string payload = """{"event":"completed"}""";

        var competingInsert = new ConcurrentInboxInsertInterceptor(async cancellationToken =>
        {
            await using var competingContext = database.CreateDbContext();
            competingContext.WorkflowInboxMessages.Add(CreateMessage(eventId, payload));
            await competingContext.SaveChangesAsync(cancellationToken);
        });

        await using var dbContext = database.CreateDbContext(competingInsert);
        var repository = new WorkflowInboxRepository(dbContext);

        // A second SQL Server connection wins the unique EventId insert after
        // this request's lookup but before its SaveChanges call.
        var result = await repository.RecordAsync(
            CreateMessage(eventId, payload),
            CancellationToken.None);

        Assert.Equal(WorkflowInboxRecordOutcome.Duplicate, result);

        await using var verificationContext = database.CreateDbContext();
        Assert.Equal(1, await verificationContext.WorkflowInboxMessages.CountAsync());
    }

    [Fact]
    public async Task ClaimBatchAsync_PendingMessage_ShouldAcquireLeaseAndIncrementAttempts()
    {
        await using var database = await WorkflowInboxTestDatabase.CreateAsync();
        var now = DateTimeOffset.UtcNow;
        var eventId = Guid.NewGuid();

        await using (var seedContext = database.CreateDbContext())
        {
            seedContext.WorkflowInboxMessages.Add(
                CreateMessage(eventId, """{"event":"completed"}""", now.AddMinutes(-1)));
            await seedContext.SaveChangesAsync();
        }

        await using var dbContext = database.CreateDbContext();
        var repository = new WorkflowInboxRepository(dbContext);

        var claimed = await repository.ClaimBatchAsync(
            10, now, now.AddMinutes(2), 10, CancellationToken.None);

        var message = Assert.Single(claimed);
        Assert.Equal(eventId, message.EventId);
        Assert.Equal(SinaHRM.Domain.Enums.WorkflowInboxStatus.Processing, message.Status);
        Assert.NotNull(message.LeaseToken);
        Assert.Equal(now.AddMinutes(2), message.LeaseExpiresAtUtc);
        Assert.Equal(1, message.AttemptCount);
        Assert.Equal(1, message.TotalAttemptCount);
        Assert.Equal(now, message.LastAttemptAtUtc);
    }

    [Fact]
    public async Task ClaimBatchAsync_ExpiredLease_ShouldReassignWithoutIncrementingAttemptCount()
    {
        await using var database = await WorkflowInboxTestDatabase.CreateAsync();
        var eventId = Guid.NewGuid();
        var firstClaimTime = DateTimeOffset.UtcNow;
        Guid firstLeaseToken;

        await using (var seedContext = database.CreateDbContext())
        {
            seedContext.WorkflowInboxMessages.Add(
                CreateMessage(eventId, """{"event":"completed"}""", firstClaimTime.AddMinutes(-1)));
            await seedContext.SaveChangesAsync();
        }

        await using (var firstContext = database.CreateDbContext())
        {
            var firstRepository = new WorkflowInboxRepository(firstContext);
            var firstClaim = Assert.Single(await firstRepository.ClaimBatchAsync(
                1, firstClaimTime, firstClaimTime.AddMinutes(2), 10, CancellationToken.None));
            firstLeaseToken = firstClaim.LeaseToken!.Value;
        }

        var reclaimTime = DateTimeOffset.UtcNow;
        await using (var expireContext = database.CreateDbContext())
        {
            await expireContext.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE [Integration].[WorkflowInboxMessages]
                SET [LeaseExpiresAtUtc] = {reclaimTime.AddSeconds(-1)}
                WHERE [EventId] = {eventId};
                """);
        }

        Guid newLeaseToken;
        await using (var reclaimContext = database.CreateDbContext())
        {
            var repository = new WorkflowInboxRepository(reclaimContext);
            var reclaimed = Assert.Single(await repository.ClaimBatchAsync(
                1, reclaimTime, reclaimTime.AddMinutes(2), 10, CancellationToken.None));

            newLeaseToken = reclaimed.LeaseToken!.Value;
            Assert.NotEqual(firstLeaseToken, newLeaseToken);
            Assert.Equal(1, reclaimed.AttemptCount);
            Assert.Equal(1, reclaimed.TotalAttemptCount);
        }

        await using (var staleOwnerContext = database.CreateDbContext())
        {
            var repository = new WorkflowInboxRepository(staleOwnerContext);
            var staleOwnerResult = await repository.MarkProcessedAsync(
                eventId, firstLeaseToken, DateTimeOffset.UtcNow, CancellationToken.None);

            Assert.False(staleOwnerResult);
        }

        await using (var currentOwnerContext = database.CreateDbContext())
        {
            var repository = new WorkflowInboxRepository(currentOwnerContext);
            var currentOwnerResult = await repository.MarkProcessedAsync(
                eventId, newLeaseToken, DateTimeOffset.UtcNow, CancellationToken.None);

            Assert.True(currentOwnerResult);
            var persisted = await currentOwnerContext.WorkflowInboxMessages
                .AsNoTracking()
                .SingleAsync(x => x.EventId == eventId);
            Assert.Equal(SinaHRM.Domain.Enums.WorkflowInboxStatus.Processed, persisted.Status);
            Assert.Null(persisted.LeaseToken);
            Assert.Null(persisted.LeaseExpiresAtUtc);
        }
    }

    [Fact]
    public async Task ScheduleRetryAsync_BelowMaximumAttempts_ShouldReturnMessageToPending()
    {
        await using var database = await WorkflowInboxTestDatabase.CreateAsync();
        var now = DateTimeOffset.UtcNow;
        var eventId = Guid.NewGuid();

        await using (var seedContext = database.CreateDbContext())
        {
            seedContext.WorkflowInboxMessages.Add(
                CreateMessage(eventId, """{"event":"completed"}""", now.AddMinutes(-1)));
            await seedContext.SaveChangesAsync();
        }

        Guid leaseToken;
        await using (var claimContext = database.CreateDbContext())
        {
            var repository = new WorkflowInboxRepository(claimContext);
            var claimed = Assert.Single(await repository.ClaimBatchAsync(
                1, now, now.AddMinutes(2), 5, CancellationToken.None));
            leaseToken = claimed.LeaseToken!.Value;
        }

        var retryAt = DateTimeOffset.UtcNow.AddMinutes(5);
        await using (var retryContext = database.CreateDbContext())
        {
            var repository = new WorkflowInboxRepository(retryContext);
            var scheduled = await repository.ScheduleRetryAsync(
                eventId, leaseToken, retryAt, "temporary failure", 5, CancellationToken.None);

            Assert.True(scheduled);
            var persisted = await retryContext.WorkflowInboxMessages
                .AsNoTracking()
                .SingleAsync(x => x.EventId == eventId);
            Assert.Equal(SinaHRM.Domain.Enums.WorkflowInboxStatus.Pending, persisted.Status);
            Assert.Equal(1, persisted.AttemptCount);
            Assert.Equal(1, persisted.TotalAttemptCount);
            Assert.Equal(retryAt, persisted.NextAttemptAtUtc);
            Assert.Equal("temporary failure", persisted.LastError);
            Assert.Null(persisted.LeaseToken);
            Assert.Null(persisted.LeaseExpiresAtUtc);
        }
    }

    [Fact]
    public async Task ScheduleRetryAsync_AtMaximumAttempts_ShouldMoveMessageToDeadLetter()
    {
        await using var database = await WorkflowInboxTestDatabase.CreateAsync();
        var now = DateTimeOffset.UtcNow;
        var eventId = Guid.NewGuid();

        await using (var seedContext = database.CreateDbContext())
        {
            seedContext.WorkflowInboxMessages.Add(
                CreateMessage(eventId, """{"event":"completed"}""", now.AddMinutes(-1)));
            await seedContext.SaveChangesAsync();
        }

        Guid leaseToken;
        await using (var claimContext = database.CreateDbContext())
        {
            var repository = new WorkflowInboxRepository(claimContext);
            var claimed = Assert.Single(await repository.ClaimBatchAsync(
                1, now, now.AddMinutes(2), 1, CancellationToken.None));
            leaseToken = claimed.LeaseToken!.Value;
        }

        await using (var retryContext = database.CreateDbContext())
        {
            var repository = new WorkflowInboxRepository(retryContext);
            var scheduled = await repository.ScheduleRetryAsync(
                eventId, leaseToken, DateTimeOffset.UtcNow.AddMinutes(1),
                "maximum attempts reached", 1, CancellationToken.None);

            Assert.True(scheduled);
            var persisted = await retryContext.WorkflowInboxMessages
                .AsNoTracking()
                .SingleAsync(x => x.EventId == eventId);
            Assert.Equal(SinaHRM.Domain.Enums.WorkflowInboxStatus.DeadLetter, persisted.Status);
            Assert.NotNull(persisted.DeadLetterAtUtc);
            Assert.Null(persisted.LeaseToken);
        }
    }

    [Fact]
    public async Task ReplayDeadLetterAsync_ShouldResetCurrentAttemptsAndKeepCumulativeAttempts()
    {
        await using var database = await WorkflowInboxTestDatabase.CreateAsync();
        var now = DateTimeOffset.UtcNow;
        var eventId = Guid.NewGuid();

        await using (var seedContext = database.CreateDbContext())
        {
            seedContext.WorkflowInboxMessages.Add(
                CreateMessage(eventId, """{"event":"completed"}""", now.AddMinutes(-1)));
            await seedContext.SaveChangesAsync();
        }

        Guid leaseToken;
        await using (var claimContext = database.CreateDbContext())
        {
            var repository = new WorkflowInboxRepository(claimContext);
            var claimed = Assert.Single(await repository.ClaimBatchAsync(
                1, now, now.AddMinutes(2), 1, CancellationToken.None));
            leaseToken = claimed.LeaseToken!.Value;
        }

        await using (var deadLetterContext = database.CreateDbContext())
        {
            var repository = new WorkflowInboxRepository(deadLetterContext);
            Assert.True(await repository.MoveToDeadLetterAsync(
                eventId, leaseToken, "permanent failure", CancellationToken.None));
        }

        var replayedAt = DateTimeOffset.UtcNow.AddMinutes(1);
        await using (var replayContext = database.CreateDbContext())
        {
            var repository = new WorkflowInboxRepository(replayContext);
            Assert.True(await repository.ReplayDeadLetterAsync(
                eventId, replayedAt, CancellationToken.None));

            var persisted = await replayContext.WorkflowInboxMessages
                .AsNoTracking()
                .SingleAsync(x => x.EventId == eventId);
            Assert.Equal(SinaHRM.Domain.Enums.WorkflowInboxStatus.Pending, persisted.Status);
            Assert.Equal(0, persisted.AttemptCount);
            Assert.Equal(1, persisted.TotalAttemptCount);
            Assert.Equal(replayedAt, persisted.NextAttemptAtUtc);
            Assert.Null(persisted.LeaseToken);
            Assert.Null(persisted.LeaseExpiresAtUtc);
        }
    }

    [Fact]
    public async Task ReapExpiredLeasesAsync_ExpiredMessageAtMaximumAttempts_ShouldMoveToDeadLetter()
    {
        await using var database = await WorkflowInboxTestDatabase.CreateAsync();
        var now = DateTimeOffset.UtcNow;
        var eventId = Guid.NewGuid();

        await using (var seedContext = database.CreateDbContext())
        {
            seedContext.WorkflowInboxMessages.Add(
                CreateMessage(eventId, """{"event":"completed"}""", now.AddMinutes(-1)));
            await seedContext.SaveChangesAsync();
        }

        await using (var claimContext = database.CreateDbContext())
        {
            var repository = new WorkflowInboxRepository(claimContext);
            Assert.Single(await repository.ClaimBatchAsync(
                1, now, now.AddMinutes(2), 1, CancellationToken.None));
        }

        var reapTime = DateTimeOffset.UtcNow;
        await using (var expireContext = database.CreateDbContext())
        {
            await expireContext.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE [Integration].[WorkflowInboxMessages]
                SET [LeaseExpiresAtUtc] = {reapTime.AddSeconds(-1)}
                WHERE [EventId] = {eventId};
                """);
        }

        await using (var reaperContext = database.CreateDbContext())
        {
            var repository = new WorkflowInboxRepository(reaperContext);
            var reaped = await repository.ReapExpiredLeasesAsync(
                10, 1, reapTime, CancellationToken.None);

            Assert.Equal(1, reaped);
            var persisted = await reaperContext.WorkflowInboxMessages
                .AsNoTracking()
                .SingleAsync(x => x.EventId == eventId);
            Assert.Equal(SinaHRM.Domain.Enums.WorkflowInboxStatus.DeadLetter, persisted.Status);
            Assert.NotNull(persisted.DeadLetterAtUtc);
            Assert.Null(persisted.LeaseToken);
            Assert.Null(persisted.LeaseExpiresAtUtc);
        }
    }


    [Fact]
    public async Task ProcessCompletionAsync_ValidCompletion_ShouldSignContractAndMarkInboxProcessedAtomically()
    {
        await using var database = await WorkflowInboxTestDatabase.CreateAsync();
        var workflowInstanceId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        var contractId = await SeedPendingSignatureContractAsync(database, workflowInstanceId);
        var now = DateTimeOffset.UtcNow;

        await using (var seedContext = database.CreateDbContext())
        {
            seedContext.WorkflowInboxMessages.Add(
                CreateMessage(eventId, """{"event":"completed"}""", now.AddMinutes(-1)));
            await seedContext.SaveChangesAsync();
        }

        Guid leaseToken;
        await using (var claimContext = database.CreateDbContext())
        {
            var repository = new WorkflowInboxRepository(claimContext);
            var claimed = Assert.Single(await repository.ClaimBatchAsync(
                1, now, now.AddMinutes(5), 10, CancellationToken.None));
            leaseToken = claimed.LeaseToken!.Value;
        }

        var completedAt = now.AddSeconds(-10);
        var processedAt = now.AddMinutes(1);
        await using (var processContext = database.CreateDbContext())
        {
            var repository = new WorkflowInboxRepository(processContext);
            var outcome = await repository.ProcessCompletionAsync(
                contractId, workflowInstanceId, completedAt, eventId, leaseToken,
                processedAt, CancellationToken.None);

            Assert.Equal(WorkflowInboxCompletionOutcome.Processed, outcome);
        }

        await using var verificationContext = database.CreateDbContext();
        var contract = await verificationContext.EmploymentContracts
            .AsNoTracking()
            .SingleAsync(x => x.Id == contractId);
        var inboxMessage = await verificationContext.WorkflowInboxMessages
            .AsNoTracking()
            .SingleAsync(x => x.EventId == eventId);

        Assert.Equal(EmploymentContractStatus.Signed, contract.Status);
        Assert.Equal(completedAt, contract.SignatureCompletedAtUtc);
        Assert.Equal(SinaHRM.Domain.Enums.WorkflowInboxStatus.Processed, inboxMessage.Status);
        Assert.Equal(processedAt, inboxMessage.ProcessedAtUtc);
        Assert.Null(inboxMessage.LeaseToken);
        Assert.Null(inboxMessage.LeaseExpiresAtUtc);
    }

    [Fact]
    public async Task ProcessCompletionAsync_WorkflowInstanceMismatch_ShouldDeadLetterInboxAndKeepContractUnchanged()
    {
        await using var database = await WorkflowInboxTestDatabase.CreateAsync();
        var actualWorkflowInstanceId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        var contractId = await SeedPendingSignatureContractAsync(database, actualWorkflowInstanceId);
        var now = DateTimeOffset.UtcNow;

        await using (var seedContext = database.CreateDbContext())
        {
            seedContext.WorkflowInboxMessages.Add(
                CreateMessage(eventId, """{"event":"completed"}""", now.AddMinutes(-1)));
            await seedContext.SaveChangesAsync();
        }

        Guid leaseToken;
        await using (var claimContext = database.CreateDbContext())
        {
            var repository = new WorkflowInboxRepository(claimContext);
            var claimed = Assert.Single(await repository.ClaimBatchAsync(
                1, now, now.AddMinutes(5), 10, CancellationToken.None));
            leaseToken = claimed.LeaseToken!.Value;
        }

        var processedAt = now.AddMinutes(1);
        await using (var processContext = database.CreateDbContext())
        {
            var repository = new WorkflowInboxRepository(processContext);
            var outcome = await repository.ProcessCompletionAsync(
                contractId, Guid.NewGuid(), now, eventId, leaseToken,
                processedAt, CancellationToken.None);

            Assert.Equal(WorkflowInboxCompletionOutcome.InvalidContractState, outcome);
        }

        await using var verificationContext = database.CreateDbContext();
        var contract = await verificationContext.EmploymentContracts
            .AsNoTracking()
            .SingleAsync(x => x.Id == contractId);
        var inboxMessage = await verificationContext.WorkflowInboxMessages
            .AsNoTracking()
            .SingleAsync(x => x.EventId == eventId);

        Assert.Equal(EmploymentContractStatus.PendingSignature, contract.Status);
        Assert.Null(contract.SignatureCompletedAtUtc);
        Assert.Equal(SinaHRM.Domain.Enums.WorkflowInboxStatus.DeadLetter, inboxMessage.Status);
        Assert.Contains("WorkflowInstanceId", inboxMessage.LastError);
        Assert.NotNull(inboxMessage.DeadLetterAtUtc);
        Assert.Null(inboxMessage.LeaseToken);
    }


    [Fact]
    public async Task ProcessCompletionAsync_LeaseExpiresBeforeInboxCommit_ShouldRollbackContractUpdate()
    {
        await using var database = await WorkflowInboxTestDatabase.CreateAsync();
        var workflowInstanceId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        var contractId = await SeedPendingSignatureContractAsync(database, workflowInstanceId);
        var now = DateTimeOffset.UtcNow;

        await using (var seedContext = database.CreateDbContext())
        {
            seedContext.WorkflowInboxMessages.Add(
                CreateMessage(eventId, """{"event":"completed"}""", now.AddMinutes(-1)));
            await seedContext.SaveChangesAsync();
        }

        Guid leaseToken;
        var leaseExpiresAt = now.AddMinutes(1);
        await using (var claimContext = database.CreateDbContext())
        {
            var repository = new WorkflowInboxRepository(claimContext);
            var claimed = Assert.Single(await repository.ClaimBatchAsync(
                1, now, leaseExpiresAt, 10, CancellationToken.None));
            leaseToken = claimed.LeaseToken!.Value;
        }
        var expiredLeaseAt = now.AddSeconds(-1);

        await using (var expireContext = database.CreateDbContext())
        {
            await expireContext.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE [Integration].[WorkflowInboxMessages]
                SET [LeaseExpiresAtUtc] = {expiredLeaseAt}
                WHERE [EventId] = {eventId};
                """);
        }

        var processedAt = now.AddMinutes(2);
        await using (var processContext = database.CreateDbContext())
        {
            var repository = new WorkflowInboxRepository(processContext);
            var outcome = await repository.ProcessCompletionAsync(
                contractId, workflowInstanceId, now.AddSeconds(-10), eventId,
                leaseToken, processedAt, CancellationToken.None);

            Assert.Equal(WorkflowInboxCompletionOutcome.LeaseLost, outcome);
        }

        await using var verificationContext = database.CreateDbContext();
        var contract = await verificationContext.EmploymentContracts
            .AsNoTracking()
            .SingleAsync(x => x.Id == contractId);
        var inboxMessage = await verificationContext.WorkflowInboxMessages
            .AsNoTracking()
            .SingleAsync(x => x.EventId == eventId);

        Assert.Equal(EmploymentContractStatus.PendingSignature, contract.Status);
        Assert.Null(contract.SignatureCompletedAtUtc);
        Assert.Equal(SinaHRM.Domain.Enums.WorkflowInboxStatus.Processing, inboxMessage.Status);
        Assert.Equal(leaseToken, inboxMessage.LeaseToken);
        Assert.Equal(expiredLeaseAt, inboxMessage.LeaseExpiresAtUtc);
        Assert.Null(inboxMessage.ProcessedAtUtc);
    }

    [Fact]
    public async Task ProcessCompletionAsync_LeaseExpiresAfterProcessingTimestampWasCaptured_ShouldRollbackContractUpdate()
    {
        await using var database = await WorkflowInboxTestDatabase.CreateAsync();
        var workflowInstanceId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        var contractId = await SeedPendingSignatureContractAsync(database, workflowInstanceId);
        var now = DateTimeOffset.UtcNow;

        await using (var seedContext = database.CreateDbContext())
        {
            seedContext.WorkflowInboxMessages.Add(
                CreateMessage(eventId, """{"event":"completed"}""", now.AddMinutes(-1)));
            await seedContext.SaveChangesAsync();
        }

        Guid leaseToken;
        await using (var claimContext = database.CreateDbContext())
        {
            var repository = new WorkflowInboxRepository(claimContext);
            var claimed = Assert.Single(await repository.ClaimBatchAsync(
                1, now, now.AddMinutes(5), 10, CancellationToken.None));
            leaseToken = claimed.LeaseToken!.Value;
        }

        // Simulate the lease expiring after the worker captured processedAtUtc,
        // but before its SQL transaction attempts to commit the completion.
        var processedAt = now.AddSeconds(-2);
        await using (var expireContext = database.CreateDbContext())
        {
            await expireContext.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE [Integration].[WorkflowInboxMessages]
                SET [LeaseExpiresAtUtc] = DATEADD(SECOND, -1, SYSUTCDATETIME())
                WHERE [EventId] = {eventId};
                """);
        }

        await using (var processContext = database.CreateDbContext())
        {
            var repository = new WorkflowInboxRepository(processContext);
            var outcome = await repository.ProcessCompletionAsync(
                contractId, workflowInstanceId, now.AddSeconds(-10), eventId,
                leaseToken, processedAt, CancellationToken.None);

            Assert.Equal(WorkflowInboxCompletionOutcome.LeaseLost, outcome);
        }

        await using var verificationContext = database.CreateDbContext();
        var contract = await verificationContext.EmploymentContracts
            .AsNoTracking()
            .SingleAsync(x => x.Id == contractId);
        var inboxMessage = await verificationContext.WorkflowInboxMessages
            .AsNoTracking()
            .SingleAsync(x => x.EventId == eventId);

        Assert.Equal(EmploymentContractStatus.PendingSignature, contract.Status);
        Assert.Null(contract.SignatureCompletedAtUtc);
        Assert.Equal(SinaHRM.Domain.Enums.WorkflowInboxStatus.Processing, inboxMessage.Status);
        Assert.Equal(leaseToken, inboxMessage.LeaseToken);
        Assert.Null(inboxMessage.ProcessedAtUtc);
    }

    [Fact]
    public async Task ProcessCompletionAsync_SecondCompletionEvent_ShouldPreserveFirstCompletion()
    {
        await using var database = await WorkflowInboxTestDatabase.CreateAsync();
        var workflowInstanceId = Guid.NewGuid();
        var firstEventId = Guid.NewGuid();
        var secondEventId = Guid.NewGuid();
        var contractId = await SeedPendingSignatureContractAsync(database, workflowInstanceId);
        var now = DateTimeOffset.UtcNow;

        await using (var seedContext = database.CreateDbContext())
        {
            seedContext.WorkflowInboxMessages.AddRange(
                CreateMessage(firstEventId, """{"event":"first-completed"}""", now.AddMinutes(-2)),
                CreateMessage(secondEventId, """{"event":"second-completed"}""", now.AddMinutes(-1)));
            await seedContext.SaveChangesAsync();
        }

        Guid firstLeaseToken;
        Guid secondLeaseToken;
        await using (var claimContext = database.CreateDbContext())
        {
            var repository = new WorkflowInboxRepository(claimContext);
            var claimed = await repository.ClaimBatchAsync(
                2, now, now.AddMinutes(5), 10, CancellationToken.None);
            firstLeaseToken = Assert.Single(claimed.Where(x => x.EventId == firstEventId)).LeaseToken!.Value;
            secondLeaseToken = Assert.Single(claimed.Where(x => x.EventId == secondEventId)).LeaseToken!.Value;
        }

        var firstCompletedAt = now.AddSeconds(-30);
        var firstProcessedAt = now.AddMinutes(1);
        await using (var firstContext = database.CreateDbContext())
        {
            var repository = new WorkflowInboxRepository(firstContext);
            var outcome = await repository.ProcessCompletionAsync(
                contractId, workflowInstanceId, firstCompletedAt, firstEventId,
                firstLeaseToken, firstProcessedAt, CancellationToken.None);

            Assert.Equal(WorkflowInboxCompletionOutcome.Processed, outcome);
        }

        var secondCompletedAt = now.AddSeconds(-5);
        var secondProcessedAt = now.AddMinutes(2);
        await using (var secondContext = database.CreateDbContext())
        {
            var repository = new WorkflowInboxRepository(secondContext);
            var outcome = await repository.ProcessCompletionAsync(
                contractId, workflowInstanceId, secondCompletedAt, secondEventId,
                secondLeaseToken, secondProcessedAt, CancellationToken.None);

            Assert.Equal(WorkflowInboxCompletionOutcome.AlreadyCompleted, outcome);
        }

        await using var verificationContext = database.CreateDbContext();
        var contract = await verificationContext.EmploymentContracts
            .AsNoTracking()
            .SingleAsync(x => x.Id == contractId);
        var secondInboxMessage = await verificationContext.WorkflowInboxMessages
            .AsNoTracking()
            .SingleAsync(x => x.EventId == secondEventId);

        Assert.Equal(EmploymentContractStatus.Signed, contract.Status);
        Assert.Equal(firstCompletedAt, contract.SignatureCompletedAtUtc);
        Assert.Equal(SinaHRM.Domain.Enums.WorkflowInboxStatus.Processed, secondInboxMessage.Status);
        Assert.Equal(secondProcessedAt, secondInboxMessage.ProcessedAtUtc);
    }


    [Fact]
    public async Task ProcessRejectionAsync_ValidRejection_ShouldRejectContractAndCompleteMetadataAtomically()
    {
        await using var database = await WorkflowInboxTestDatabase.CreateAsync();
        var workflowInstanceId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        var contractId = await SeedPendingRejectionContractAsync(database, workflowInstanceId);
        var now = DateTimeOffset.UtcNow;
        var rejectedAt = now.AddSeconds(-10);
        var rejectedByUserId = Guid.NewGuid();

        await using (var seedContext = database.CreateDbContext())
        {
            seedContext.WorkflowInboxMessages.Add(
                CreateRejectionMessage(eventId, now.AddMinutes(-1)));
            await seedContext.SaveChangesAsync();
        }

        Guid leaseToken;
        await using (var claimContext = database.CreateDbContext())
        {
            var repository = new WorkflowInboxRepository(claimContext);
            var claimed = Assert.Single(await repository.ClaimBatchAsync(
                1, now, now.AddMinutes(5), 10, CancellationToken.None));
            leaseToken = claimed.LeaseToken!.Value;
        }

        var processedAt = now.AddMinutes(1);
        await using (var processContext = database.CreateDbContext())
        {
            var repository = new WorkflowInboxRepository(processContext);
            var outcome = await repository.ProcessRejectionAsync(
                contractId, workflowInstanceId, rejectedAt, rejectedByUserId,
                eventId, leaseToken, processedAt, CancellationToken.None);

            Assert.Equal(WorkflowInboxRejectionOutcome.Processed, outcome);
        }

        await using var verificationContext = database.CreateDbContext();
        var contract = await verificationContext.EmploymentContracts
            .AsNoTracking()
            .SingleAsync(x => x.Id == contractId);
        var rejection = await verificationContext.EmploymentContractRejections
            .AsNoTracking()
            .SingleAsync(x => x.EmploymentContractId == contractId);
        var inboxMessage = await verificationContext.WorkflowInboxMessages
            .AsNoTracking()
            .SingleAsync(x => x.EventId == eventId);

        Assert.Equal(EmploymentContractStatus.Rejected, contract.Status);
        Assert.Equal(rejectedAt, rejection.RejectedAtUtc);
        Assert.Equal(rejectedByUserId, rejection.RejectedByUserId);
        Assert.Equal(SinaHRM.Domain.Enums.WorkflowInboxStatus.Processed, inboxMessage.Status);
        Assert.Equal(processedAt, inboxMessage.ProcessedAtUtc);
        Assert.Null(inboxMessage.LeaseToken);
        Assert.Null(inboxMessage.LeaseExpiresAtUtc);
    }

    [Fact]
    public async Task ProcessRejectionAsync_WorkflowInstanceMismatch_ShouldDeadLetterInboxAndKeepContractAndRejectionUnchanged()
    {
        await using var database = await WorkflowInboxTestDatabase.CreateAsync();
        var actualWorkflowInstanceId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        var contractId = await SeedPendingRejectionContractAsync(database, actualWorkflowInstanceId);
        var now = DateTimeOffset.UtcNow;

        await using (var seedContext = database.CreateDbContext())
        {
            seedContext.WorkflowInboxMessages.Add(CreateRejectionMessage(eventId, now.AddMinutes(-1)));
            await seedContext.SaveChangesAsync();
        }

        Guid leaseToken;
        await using (var claimContext = database.CreateDbContext())
        {
            var repository = new WorkflowInboxRepository(claimContext);
            var claimed = Assert.Single(await repository.ClaimBatchAsync(
                1, now, now.AddMinutes(5), 10, CancellationToken.None));
            leaseToken = claimed.LeaseToken!.Value;
        }

        await using (var processContext = database.CreateDbContext())
        {
            var repository = new WorkflowInboxRepository(processContext);
            var outcome = await repository.ProcessRejectionAsync(
                contractId, Guid.NewGuid(), now, Guid.NewGuid(),
                eventId, leaseToken, now.AddMinutes(1), CancellationToken.None);

            Assert.Equal(WorkflowInboxRejectionOutcome.InvalidContractState, outcome);
        }

        await using var verificationContext = database.CreateDbContext();
        var contract = await verificationContext.EmploymentContracts
            .AsNoTracking()
            .SingleAsync(x => x.Id == contractId);
        var rejection = await verificationContext.EmploymentContractRejections
            .AsNoTracking()
            .SingleAsync(x => x.EmploymentContractId == contractId);
        var inboxMessage = await verificationContext.WorkflowInboxMessages
            .AsNoTracking()
            .SingleAsync(x => x.EventId == eventId);

        Assert.Equal(EmploymentContractStatus.PendingSignature, contract.Status);
        Assert.Null(rejection.RejectedAtUtc);
        Assert.Null(rejection.RejectedByUserId);
        Assert.Equal(SinaHRM.Domain.Enums.WorkflowInboxStatus.DeadLetter, inboxMessage.Status);
        Assert.Contains("No matching valid pending contract rejection", inboxMessage.LastError);
        Assert.NotNull(inboxMessage.DeadLetterAtUtc);
        Assert.Null(inboxMessage.LeaseToken);
    }

    [Fact]
    public async Task ProcessRejectionAsync_DuplicateRejectionEvent_ShouldPreserveFirstRejection()
    {
        await using var database = await WorkflowInboxTestDatabase.CreateAsync();
        var workflowInstanceId = Guid.NewGuid();
        var firstEventId = Guid.NewGuid();
        var secondEventId = Guid.NewGuid();
        var contractId = await SeedPendingRejectionContractAsync(database, workflowInstanceId);
        var now = DateTimeOffset.UtcNow;

        await using (var seedContext = database.CreateDbContext())
        {
            seedContext.WorkflowInboxMessages.AddRange(
                CreateRejectionMessage(firstEventId, now.AddMinutes(-2)),
                CreateRejectionMessage(secondEventId, now.AddMinutes(-1)));
            await seedContext.SaveChangesAsync();
        }

        Guid firstLeaseToken;
        Guid secondLeaseToken;
        await using (var claimContext = database.CreateDbContext())
        {
            var repository = new WorkflowInboxRepository(claimContext);
            var claimed = await repository.ClaimBatchAsync(
                2, now, now.AddMinutes(5), 10, CancellationToken.None);
            firstLeaseToken = Assert.Single(claimed, x => x.EventId == firstEventId).LeaseToken!.Value;
            secondLeaseToken = Assert.Single(claimed, x => x.EventId == secondEventId).LeaseToken!.Value;
        }

        var firstRejectedAt = now.AddSeconds(-30);
        var firstRejectedByUserId = Guid.NewGuid();
        await using (var firstContext = database.CreateDbContext())
        {
            var repository = new WorkflowInboxRepository(firstContext);
            var outcome = await repository.ProcessRejectionAsync(
                contractId, workflowInstanceId, firstRejectedAt, firstRejectedByUserId,
                firstEventId, firstLeaseToken, now.AddMinutes(1), CancellationToken.None);

            Assert.Equal(WorkflowInboxRejectionOutcome.Processed, outcome);
        }

        await using (var secondContext = database.CreateDbContext())
        {
            var repository = new WorkflowInboxRepository(secondContext);
            var outcome = await repository.ProcessRejectionAsync(
                contractId, workflowInstanceId, now.AddSeconds(-5), Guid.NewGuid(),
                secondEventId, secondLeaseToken, now.AddMinutes(2), CancellationToken.None);

            Assert.Equal(WorkflowInboxRejectionOutcome.AlreadyRejected, outcome);
        }

        await using var verificationContext = database.CreateDbContext();
        var contract = await verificationContext.EmploymentContracts
            .AsNoTracking()
            .SingleAsync(x => x.Id == contractId);
        var rejection = await verificationContext.EmploymentContractRejections
            .AsNoTracking()
            .SingleAsync(x => x.EmploymentContractId == contractId);
        var secondInboxMessage = await verificationContext.WorkflowInboxMessages
            .AsNoTracking()
            .SingleAsync(x => x.EventId == secondEventId);

        Assert.Equal(EmploymentContractStatus.Rejected, contract.Status);
        Assert.Equal(firstRejectedAt, rejection.RejectedAtUtc);
        Assert.Equal(firstRejectedByUserId, rejection.RejectedByUserId);
        Assert.Equal(SinaHRM.Domain.Enums.WorkflowInboxStatus.Processed, secondInboxMessage.Status);
    }

    [Fact]
    public async Task ProcessRejectionAsync_CompletionAlreadyWon_ShouldPreserveSignedContract()
    {
        await using var database = await WorkflowInboxTestDatabase.CreateAsync();
        var workflowInstanceId = Guid.NewGuid();
        var completionEventId = Guid.NewGuid();
        var rejectionEventId = Guid.NewGuid();
        var contractId = await SeedPendingRejectionContractAsync(database, workflowInstanceId);
        var now = DateTimeOffset.UtcNow;

        await using (var seedContext = database.CreateDbContext())
        {
            seedContext.WorkflowInboxMessages.AddRange(
                CreateMessage(completionEventId, """{"event":"completed"}""", now.AddMinutes(-2)),
                CreateRejectionMessage(rejectionEventId, now.AddMinutes(-1)));
            await seedContext.SaveChangesAsync();
        }

        Guid completionLeaseToken;
        Guid rejectionLeaseToken;
        await using (var claimContext = database.CreateDbContext())
        {
            var repository = new WorkflowInboxRepository(claimContext);
            var claimed = await repository.ClaimBatchAsync(
                2, now, now.AddMinutes(5), 10, CancellationToken.None);
            completionLeaseToken = Assert.Single(claimed, x => x.EventId == completionEventId).LeaseToken!.Value;
            rejectionLeaseToken = Assert.Single(claimed, x => x.EventId == rejectionEventId).LeaseToken!.Value;
        }

        var completedAt = now.AddSeconds(-20);
        await using (var completionContext = database.CreateDbContext())
        {
            var repository = new WorkflowInboxRepository(completionContext);
            var outcome = await repository.ProcessCompletionAsync(
                contractId, workflowInstanceId, completedAt, completionEventId,
                completionLeaseToken, now.AddMinutes(1), CancellationToken.None);

            Assert.Equal(WorkflowInboxCompletionOutcome.Processed, outcome);
        }

        await using (var rejectionContext = database.CreateDbContext())
        {
            var repository = new WorkflowInboxRepository(rejectionContext);
            var outcome = await repository.ProcessRejectionAsync(
                contractId, workflowInstanceId, now, Guid.NewGuid(),
                rejectionEventId, rejectionLeaseToken, now.AddMinutes(2), CancellationToken.None);

            Assert.Equal(WorkflowInboxRejectionOutcome.AlreadyRejected, outcome);
        }

        await using var verificationContext = database.CreateDbContext();
        var contract = await verificationContext.EmploymentContracts
            .AsNoTracking()
            .SingleAsync(x => x.Id == contractId);
        var rejection = await verificationContext.EmploymentContractRejections
            .AsNoTracking()
            .SingleAsync(x => x.EmploymentContractId == contractId);
        var rejectionInboxMessage = await verificationContext.WorkflowInboxMessages
            .AsNoTracking()
            .SingleAsync(x => x.EventId == rejectionEventId);

        Assert.Equal(EmploymentContractStatus.Signed, contract.Status);
        Assert.Equal(completedAt, contract.SignatureCompletedAtUtc);
        Assert.Null(rejection.RejectedAtUtc);
        Assert.Null(rejection.RejectedByUserId);
        Assert.Equal(SinaHRM.Domain.Enums.WorkflowInboxStatus.Processed, rejectionInboxMessage.Status);
    }

    [Fact]
    public async Task ProcessRejectionAsync_LeaseExpiresBeforeInboxCommit_ShouldRollbackContractAndRejectionUpdates()
    {
        await using var database = await WorkflowInboxTestDatabase.CreateAsync();
        var workflowInstanceId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        var contractId = await SeedPendingRejectionContractAsync(database, workflowInstanceId);
        var now = DateTimeOffset.UtcNow;

        await using (var seedContext = database.CreateDbContext())
        {
            seedContext.WorkflowInboxMessages.Add(CreateRejectionMessage(eventId, now.AddMinutes(-1)));
            await seedContext.SaveChangesAsync();
        }

        Guid leaseToken;
        await using (var claimContext = database.CreateDbContext())
        {
            var repository = new WorkflowInboxRepository(claimContext);
            var claimed = Assert.Single(await repository.ClaimBatchAsync(
                1, now, now.AddMinutes(5), 10, CancellationToken.None));
            leaseToken = claimed.LeaseToken!.Value;
        }

        await using (var expireContext = database.CreateDbContext())
        {
            await expireContext.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE [Integration].[WorkflowInboxMessages]
                SET [LeaseExpiresAtUtc] = DATEADD(SECOND, -1, SYSUTCDATETIME())
                WHERE [EventId] = {eventId};
                """);
        }

        await using (var processContext = database.CreateDbContext())
        {
            var repository = new WorkflowInboxRepository(processContext);
            var outcome = await repository.ProcessRejectionAsync(
                contractId, workflowInstanceId, now, Guid.NewGuid(),
                eventId, leaseToken, now.AddMinutes(1), CancellationToken.None);

            Assert.Equal(WorkflowInboxRejectionOutcome.LeaseLost, outcome);
        }

        await using var verificationContext = database.CreateDbContext();
        var contract = await verificationContext.EmploymentContracts
            .AsNoTracking()
            .SingleAsync(x => x.Id == contractId);
        var rejection = await verificationContext.EmploymentContractRejections
            .AsNoTracking()
            .SingleAsync(x => x.EmploymentContractId == contractId);
        var inboxMessage = await verificationContext.WorkflowInboxMessages
            .AsNoTracking()
            .SingleAsync(x => x.EventId == eventId);

        Assert.Equal(EmploymentContractStatus.PendingSignature, contract.Status);
        Assert.Null(rejection.RejectedAtUtc);
        Assert.Null(rejection.RejectedByUserId);
        Assert.Equal(SinaHRM.Domain.Enums.WorkflowInboxStatus.Processing, inboxMessage.Status);
        Assert.Equal(leaseToken, inboxMessage.LeaseToken);
        Assert.NotNull(inboxMessage.LeaseExpiresAtUtc);
        Assert.Null(inboxMessage.ProcessedAtUtc);
    }

    private static async Task<int> SeedPendingRejectionContractAsync(
        WorkflowInboxTestDatabase database,
        Guid workflowInstanceId)
    {
        var contractId = await SeedPendingSignatureContractAsync(database, workflowInstanceId);

        await using var dbContext = database.CreateDbContext();
        var reason = new ContractRejectionReason
        {
            Code = $"TEST-{Guid.NewGuid():N}",
            Title = "Test rejection reason",
            IsActive = true,
            IsOther = false,
            DisplayOrder = 1
        };
        dbContext.ContractRejectionReasons.Add(reason);
        await dbContext.SaveChangesAsync();

        var pendingRejection = EmploymentContractRejection.CreatePending(
            contractId,
            reason,
            otherReasonText: null,
            workflowInstanceId,
            workflowTaskId: Guid.NewGuid(),
            requestedByUserId: Guid.NewGuid(),
            actionRequestId: Guid.NewGuid());
        dbContext.EmploymentContractRejections.Add(pendingRejection);
        await dbContext.SaveChangesAsync();

        return contractId;
    }

    private static WorkflowInboxMessage CreateRejectionMessage(
        Guid eventId,
        DateTimeOffset? receivedAtUtc = null) =>
        WorkflowInboxMessage.Create(
            eventId,
            "workflow.rejected.v1",
            """{"event":"rejected"}""",
            receivedAtUtc ?? DateTimeOffset.UtcNow);

    private static async Task<int> SeedPendingSignatureContractAsync(
        WorkflowInboxTestDatabase database,
        Guid workflowInstanceId)
    {
        await using var dbContext = database.CreateDbContext();
        var template = await dbContext.EmploymentContractTemplates
            .AsTracking()
            .SingleAsync(x => x.Id == 1);

        var templateVersion = new EmploymentContractTemplateVersion
        {
            VersionNumber = 1,
            TemplateText = "Test employment contract template",
            EmploymentContractTemplateId = template.Id,
            Template = template
        };

        var membership = new Membership { CompanyName = "Test membership" };
        var profession = new Profession { JobName = "Test profession" };
        var jobLocation = new JobLocation
        {
            JobLocationName = "Test location",
            Branch = Branch.headquarter
        };

        var uniqueCode = Guid.NewGuid().ToString("N")[..10];
        var employee = new Employee
        {
            PersonnelCode = uniqueCode,
            FirstName = "Test",
            LastName = "Employee",
            FatherName = "Test Father",
            NationalCode = uniqueCode,
            BirthCertificateNumber = uniqueCode,
            PlaceBirth = "Test City",
            PlaceOfIssuanceOfBirthCertificate = "Test City",
            Gneder = Gender.male,
            EducationalQualification = EducationalQualification.bachelor,
            MaritalStatus = MaritalStatus.single,
            Membership = membership,
            Profession = profession,
            JobLocation = jobLocation
        };

        var contract = new EmploymentContract
        {
            Employee = employee,
            TemplateVersion = templateVersion,
            ContractNumber = $"TEST-{Guid.NewGuid():N}",
            ContractType = EmploymentContractType.Permanent,
            Status = EmploymentContractStatus.PendingSignature,
            StartDate = DateOnly.FromDateTime(DateTime.UtcNow),
            FinalText = "Test contract text",
            WorkflowInstanceId = workflowInstanceId
        };

        dbContext.EmploymentContracts.Add(contract);
        await dbContext.SaveChangesAsync();
        return contract.Id;
    }

    private static WorkflowInboxMessage CreateMessage(
        Guid eventId,
        string payload,
        DateTimeOffset? receivedAtUtc = null) =>
        WorkflowInboxMessage.Create(eventId, payload, receivedAtUtc ?? DateTimeOffset.UtcNow);
}

internal sealed class WorkflowInboxTestDatabase : IAsyncDisposable
{
    private readonly string _connectionString;

    private WorkflowInboxTestDatabase(string connectionString)
    {
        _connectionString = connectionString;
    }

    public static async Task<WorkflowInboxTestDatabase> CreateAsync()
    {
        var configuredConnectionString =
            Environment.GetEnvironmentVariable("SINAHRM_TEST_SQLSERVER_CONNECTION_STRING");

        if (string.IsNullOrWhiteSpace(configuredConnectionString))
        {
            throw new InvalidOperationException(
                "Set SINAHRM_TEST_SQLSERVER_CONNECTION_STRING to a SQL Server connection string " +
                "for a test-capable SQL Server instance. Each test creates and drops an isolated database.");
        }

        var connectionStringBuilder = new SqlConnectionStringBuilder(configuredConnectionString)
        {
            InitialCatalog = $"SinaHRM_WorkflowInboxTests_{Guid.NewGuid():N}"
        };

        var database = new WorkflowInboxTestDatabase(connectionStringBuilder.ConnectionString);

        await using var dbContext = database.CreateDbContext();
        await dbContext.Database.EnsureCreatedAsync();

        return database;
    }

    public SinaHRMDbContext CreateDbContext(params IInterceptor[] interceptors)
    {
        var optionsBuilder = new DbContextOptionsBuilder<SinaHRMDbContext>()
            .UseSqlServer(_connectionString);

        if (interceptors.Length > 0)
            optionsBuilder.AddInterceptors(interceptors);

        return new SinaHRMDbContext(optionsBuilder.Options);
    }

    public async ValueTask DisposeAsync()
    {
        await using var dbContext = CreateDbContext();
        await dbContext.Database.EnsureDeletedAsync();
    }
}

internal sealed class ConcurrentInboxInsertInterceptor : SaveChangesInterceptor
{
    private readonly Func<CancellationToken, Task> _insertCompetingMessage;
    private int _hasInserted;

    public ConcurrentInboxInsertInterceptor(
        Func<CancellationToken, Task> insertCompetingMessage)
    {
        _insertCompetingMessage = insertCompetingMessage;
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _hasInserted, 1) == 0)
            await _insertCompetingMessage(cancellationToken);

        return result;
    }
}
