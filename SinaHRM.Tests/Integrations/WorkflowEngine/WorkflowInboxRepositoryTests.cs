using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SinaHRM.Application.Integrations.WorkflowEngine.Contracts;
using SinaHRM.Domain.Entities;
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
