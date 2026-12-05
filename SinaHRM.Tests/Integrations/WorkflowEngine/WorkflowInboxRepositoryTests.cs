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

    private static WorkflowInboxMessage CreateMessage(Guid eventId, string payload) =>
        WorkflowInboxMessage.Create(eventId, payload, DateTimeOffset.UtcNow);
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
