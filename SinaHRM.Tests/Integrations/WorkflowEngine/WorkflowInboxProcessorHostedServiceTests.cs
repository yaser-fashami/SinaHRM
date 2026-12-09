using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SinaHRM.Application.Abstractions.Persistence;
using SinaHRM.Application.Integrations.WorkflowEngine.Contracts;
using SinaHRM.Application.Integrations.WorkflowEngine.Services;
using SinaHRM.Domain.Entities;
using SinaHRM.WebAPI.BackgroundServices;
using Xunit;

namespace SinaHRM.Tests.Integrations.WorkflowEngine;

public sealed class WorkflowInboxProcessorHostedServiceTests
{
    [Fact]
    public async Task ExecuteAsync_WhenOneMessageFails_ShouldScheduleRetryAndContinueBatch()
    {
        var failedEventId = Guid.NewGuid();
        var successfulEventId = Guid.NewGuid();
        var repository = new FakeWorkflowInboxRepository
        {
            ThrowOnEventId = failedEventId
        };
        repository.Messages =
        [
            CreateLeasedMessage(failedEventId, attemptCount: 1),
            CreateLeasedMessage(successfulEventId, attemptCount: 1)
        ];
        repository.ExpectedProcessedCount = 1;

        var startedAt = DateTimeOffset.UtcNow;
        await using var host = await TestHostedService.StartAsync(repository);

        await repository.Processed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await host.StopAsync();

        Assert.Equal(2, repository.ProcessCompletionCalls);
        Assert.Equal(new[] { failedEventId, successfulEventId }, repository.ProcessedEventIds);
        Assert.Equal(1, repository.ScheduleRetryCalls);
        Assert.Equal(failedEventId, repository.RetriedEventId);
        Assert.Equal(3, repository.RetryMaxAttempts);
        Assert.NotNull(repository.RetryNextAttemptAtUtc);
        Assert.InRange(
            repository.RetryNextAttemptAtUtc!.Value,
            startedAt.AddSeconds(4),
            DateTimeOffset.UtcNow.AddSeconds(6));
        Assert.Contains("simulated processing failure", repository.RetryError);
    }

    [Fact]
    public async Task ExecuteAsync_WhenLeaseIsLost_ShouldNotScheduleRetryAndShouldContinueBatch()
    {
        var leaseLostEventId = Guid.NewGuid();
        var successfulEventId = Guid.NewGuid();
        var repository = new FakeWorkflowInboxRepository
        {
            ReturnLeaseLostForEventId = leaseLostEventId
        };
        repository.Messages =
        [
            CreateLeasedMessage(leaseLostEventId, attemptCount: 1),
            CreateLeasedMessage(successfulEventId, attemptCount: 1)
        ];
        repository.ExpectedProcessedCount = 2;

        await using var host = await TestHostedService.StartAsync(repository);

        await repository.Processed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await host.StopAsync();

        Assert.Equal(2, repository.ProcessCompletionCalls);
        Assert.Equal(new[] { leaseLostEventId, successfulEventId }, repository.ProcessedEventIds);
        Assert.Equal(0, repository.ScheduleRetryCalls);
    }

    [Fact]
    public async Task ExecuteAsync_WhenShutdownOccursDuringMessage_ShouldStopBeforeNextMessage()
    {
        var blockingEventId = Guid.NewGuid();
        var nextEventId = Guid.NewGuid();
        var repository = new FakeWorkflowInboxRepository
        {
            BlockOnEventId = blockingEventId
        };
        repository.Messages =
        [
            CreateLeasedMessage(blockingEventId, attemptCount: 1),
            CreateLeasedMessage(nextEventId, attemptCount: 1)
        ];

        await using var host = await TestHostedService.StartAsync(repository);

        await repository.BlockingProcessStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await host.StopAsync();

        Assert.Equal(1, repository.ProcessCompletionCalls);
        Assert.Equal(new[] { blockingEventId }, repository.ProcessedEventIds);
        Assert.Equal(0, repository.ScheduleRetryCalls);
    }

    [Fact]
    public async Task ExecuteAsync_ShouldPassConfiguredBatchLeaseAndAttemptLimitsToRepository()
    {
        var repository = new FakeWorkflowInboxRepository();
        repository.Messages = [];
        repository.ExpectedClaimCount = 1;

        await using var host = await TestHostedService.StartAsync(
            repository,
            batchSize: 7,
            maxAttempts: 4,
            leaseSeconds: 90);

        await repository.Claimed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await host.StopAsync();

        Assert.Equal(7, repository.ClaimBatchSize);
        Assert.Equal(4, repository.ClaimMaxAttempts);
        Assert.NotNull(repository.ClaimNowUtc);
        Assert.NotNull(repository.ClaimLeaseExpiresAtUtc);
        Assert.InRange(
            repository.ClaimLeaseExpiresAtUtc!.Value - repository.ClaimNowUtc!.Value,
            TimeSpan.FromSeconds(89.9),
            TimeSpan.FromSeconds(90.1));
    }

    private static WorkflowInboxMessage CreateLeasedMessage(Guid eventId, int attemptCount)
    {
        var completion = new WorkflowCompletedEvent
        {
            EventId = eventId,
            WorkflowInstanceId = Guid.NewGuid(),
            BusinessType = "EmploymentContract",
            BusinessReference = "123",
            CompletedAtUtc = DateTimeOffset.UtcNow
        };
        var message = WorkflowInboxMessage.Create(
            eventId,
            JsonSerializer.Serialize(completion, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            DateTimeOffset.UtcNow);

        SetPrivateProperty(message, nameof(WorkflowInboxMessage.LeaseToken), Guid.NewGuid());
        SetPrivateProperty(message, nameof(WorkflowInboxMessage.AttemptCount), attemptCount);
        return message;
    }

    private static void SetPrivateProperty<T>(WorkflowInboxMessage message, string propertyName, T value)
    {
        typeof(WorkflowInboxMessage)
            .GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public)!
            .SetValue(message, value);
    }

    private sealed class TestHostedService : IAsyncDisposable
    {
        private readonly ServiceProvider _serviceProvider;
        private readonly WorkflowInboxProcessorHostedService _service;

        private TestHostedService(
            ServiceProvider serviceProvider,
            WorkflowInboxProcessorHostedService service)
        {
            _serviceProvider = serviceProvider;
            _service = service;
        }

        public static async Task<TestHostedService> StartAsync(
            FakeWorkflowInboxRepository repository,
            int batchSize = 20,
            int maxAttempts = 3,
            int leaseSeconds = 120)
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddScoped<IWorkflowInboxRepository>(_ => repository);
            services.AddScoped<WorkflowInboxProcessor>();

            var serviceProvider = services.BuildServiceProvider();
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["WorkflowIntegration:InboxProcessor:BatchSize"] = batchSize.ToString(),
                    ["WorkflowIntegration:InboxProcessor:MaxAttempts"] = maxAttempts.ToString(),
                    ["WorkflowIntegration:InboxProcessor:LeaseSeconds"] = leaseSeconds.ToString(),
                    ["WorkflowIntegration:InboxProcessor:IntervalSeconds"] = "3600"
                })
                .Build();

            var hostedService = new WorkflowInboxProcessorHostedService(
                serviceProvider.GetRequiredService<IServiceScopeFactory>(),
                configuration,
                NullLogger<WorkflowInboxProcessorHostedService>.Instance);

            await hostedService.StartAsync(CancellationToken.None);
            return new TestHostedService(serviceProvider, hostedService);
        }

        public Task StopAsync() => _service.StopAsync(CancellationToken.None);

        public async ValueTask DisposeAsync()
        {
            await _service.StopAsync(CancellationToken.None);
            _service.Dispose();
            await _serviceProvider.DisposeAsync();
        }
    }

    private sealed class FakeWorkflowInboxRepository : IWorkflowInboxRepository
    {
        public IReadOnlyList<WorkflowInboxMessage> Messages { get; set; } = [];
        public Guid? ThrowOnEventId { get; init; }
        public Guid? ReturnLeaseLostForEventId { get; init; }
        public Guid? BlockOnEventId { get; init; }
        public int ExpectedProcessedCount { get; set; }
        public int ExpectedClaimCount { get; set; }
        public int ClaimBatchSize { get; private set; }
        public int ClaimMaxAttempts { get; private set; }
        public DateTimeOffset? ClaimNowUtc { get; private set; }
        public DateTimeOffset? ClaimLeaseExpiresAtUtc { get; private set; }
        public int ProcessCompletionCalls { get; private set; }
        public List<Guid> ProcessedEventIds { get; } = [];
        public int ScheduleRetryCalls { get; private set; }
        public Guid? RetriedEventId { get; private set; }
        public int RetryMaxAttempts { get; private set; }
        public DateTimeOffset? RetryNextAttemptAtUtc { get; private set; }
        public string? RetryError { get; private set; }
        public TaskCompletionSource<bool> Processed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> Claimed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> BlockingProcessStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<WorkflowInboxRecordOutcome> RecordAsync(WorkflowInboxMessage message, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<WorkflowInboxMessage>> ClaimBatchAsync(
            int batchSize,
            DateTimeOffset nowUtc,
            DateTimeOffset leaseExpiresAtUtc,
            int maxAttempts,
            CancellationToken cancellationToken)
        {
            ClaimBatchSize = batchSize;
            ClaimMaxAttempts = maxAttempts;
            ClaimNowUtc = nowUtc;
            ClaimLeaseExpiresAtUtc = leaseExpiresAtUtc;
            Claimed.TrySetResult(true);
            return Task.FromResult(Messages);
        }

        public Task<bool> MarkProcessedAsync(Guid eventId, Guid leaseToken, DateTimeOffset processedAtUtc, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<bool> ScheduleRetryAsync(
            Guid eventId,
            Guid leaseToken,
            DateTimeOffset nextAttemptAtUtc,
            string error,
            int maxAttempts,
            CancellationToken cancellationToken)
        {
            ScheduleRetryCalls++;
            RetriedEventId = eventId;
            RetryNextAttemptAtUtc = nextAttemptAtUtc;
            RetryError = error;
            RetryMaxAttempts = maxAttempts;
            return Task.FromResult(true);
        }

        public Task<bool> MoveToDeadLetterAsync(Guid eventId, Guid leaseToken, string error, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<bool> ReplayDeadLetterAsync(Guid eventId, DateTimeOffset replayedAtUtc, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<int> ReapExpiredLeasesAsync(int batchSize, int maxAttempts, DateTimeOffset nowUtc, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<WorkflowInboxRejectionOutcome> ProcessRejectionAsync(
            int contractId,
            Guid workflowInstanceId,
            DateTimeOffset rejectedAtUtc,
            Guid rejectedByUserId,
            Guid eventId,
            Guid leaseToken,
            DateTimeOffset processedAtUtc,
            CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<WorkflowInboxStageChangeOutcome> ProcessStageChangeAsync(
            int contractId,
            Guid workflowInstanceId,
            string currentNodeCode,
            Guid eventId,
            Guid leaseToken,
            DateTimeOffset processedAtUtc,
            CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public async Task<WorkflowInboxCompletionOutcome> ProcessCompletionAsync(
            int contractId,
            Guid workflowInstanceId,
            DateTimeOffset completedAtUtc,
            Guid eventId,
            Guid leaseToken,
            DateTimeOffset processedAtUtc,
            CancellationToken cancellationToken)
        {
            ProcessCompletionCalls++;
            ProcessedEventIds.Add(eventId);

            if (BlockOnEventId == eventId)
            {
                BlockingProcessStarted.TrySetResult(true);
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }

            if (ThrowOnEventId == eventId)
                throw new InvalidOperationException("simulated processing failure");

            if (ProcessedEventIds.Count >= ExpectedProcessedCount)
                Processed.TrySetResult(true);

            return ReturnLeaseLostForEventId == eventId
                ? WorkflowInboxCompletionOutcome.LeaseLost
                : WorkflowInboxCompletionOutcome.Processed;
        }
    }
}
