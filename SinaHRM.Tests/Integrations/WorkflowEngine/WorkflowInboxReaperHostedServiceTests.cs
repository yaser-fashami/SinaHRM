using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SinaHRM.Application.Abstractions.Persistence;
using SinaHRM.Application.Integrations.WorkflowEngine.Contracts;
using SinaHRM.Domain.Entities;
using SinaHRM.WebAPI.BackgroundServices;
using Xunit;

namespace SinaHRM.Tests.Integrations.WorkflowEngine;

public sealed class WorkflowInboxReaperHostedServiceTests
{
    [Fact]
    public async Task ExecuteAsync_ShouldPassConfiguredBatchAndAttemptLimitsToRepository()
    {
        var repository = new FakeWorkflowInboxRepository();
        await using var host = await TestHostedService.StartAsync(
            repository, batchSize: 7, maxAttempts: 4, intervalSeconds: 3600);

        await repository.FirstCall.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await host.StopAsync();

        Assert.Equal(1, repository.ReapCalls);
        Assert.Equal(7, repository.BatchSize);
        Assert.Equal(4, repository.MaxAttempts);
        Assert.NotNull(repository.NowUtc);
    }

    [Fact]
    public async Task ExecuteAsync_WhenRepositoryThrows_ShouldRetryOnNextInterval()
    {
        var repository = new FakeWorkflowInboxRepository
        {
            ThrowOnFirstCall = true
        };
        await using var host = await TestHostedService.StartAsync(
            repository, intervalSeconds: 1);

        await repository.SecondCall.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await host.StopAsync();

        Assert.Equal(2, repository.ReapCalls);
    }

    [Fact]
    public async Task ExecuteAsync_WhenShutdownOccursDuringReap_ShouldStopWithoutAnotherIteration()
    {
        var repository = new FakeWorkflowInboxRepository
        {
            BlockUntilCancelled = true
        };
        await using var host = await TestHostedService.StartAsync(repository);

        await repository.FirstCall.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await host.StopAsync();

        Assert.Equal(1, repository.ReapCalls);
        Assert.True(repository.CancellationObserved);
    }

    [Theory]
    [InlineData(0, 10, 30)]
    [InlineData(20, 0, 30)]
    [InlineData(20, 10, 0)]
    public void Constructor_WhenConfigurationIsInvalid_ShouldThrow(
        int batchSize,
        int maxAttempts,
        int intervalSeconds)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped<IWorkflowInboxRepository>(_ => new FakeWorkflowInboxRepository());
        using var provider = services.BuildServiceProvider();
        var configuration = CreateConfiguration(batchSize, maxAttempts, intervalSeconds);

        Assert.Throws<InvalidOperationException>(() =>
            new WorkflowInboxReaperHostedService(
                provider.GetRequiredService<IServiceScopeFactory>(),
                configuration,
                NullLogger<WorkflowInboxReaperHostedService>.Instance));
    }

    private static IConfiguration CreateConfiguration(
        int batchSize = 20,
        int maxAttempts = 10,
        int intervalSeconds = 30)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["WorkflowIntegration:InboxReaper:BatchSize"] = batchSize.ToString(),
                ["WorkflowIntegration:InboxReaper:MaxAttempts"] = maxAttempts.ToString(),
                ["WorkflowIntegration:InboxReaper:IntervalSeconds"] = intervalSeconds.ToString()
            })
            .Build();

    private sealed class TestHostedService : IAsyncDisposable
    {
        private readonly ServiceProvider _serviceProvider;
        private readonly WorkflowInboxReaperHostedService _service;

        private TestHostedService(
            ServiceProvider serviceProvider,
            WorkflowInboxReaperHostedService service)
        {
            _serviceProvider = serviceProvider;
            _service = service;
        }

        public static async Task<TestHostedService> StartAsync(
            FakeWorkflowInboxRepository repository,
            int batchSize = 20,
            int maxAttempts = 10,
            int intervalSeconds = 30)
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddScoped<IWorkflowInboxRepository>(_ => repository);
            var serviceProvider = services.BuildServiceProvider();

            var hostedService = new WorkflowInboxReaperHostedService(
                serviceProvider.GetRequiredService<IServiceScopeFactory>(),
                CreateConfiguration(batchSize, maxAttempts, intervalSeconds),
                NullLogger<WorkflowInboxReaperHostedService>.Instance);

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
        public bool ThrowOnFirstCall { get; init; }
        public bool BlockUntilCancelled { get; init; }
        public int ReapCalls { get; private set; }
        public int BatchSize { get; private set; }
        public int MaxAttempts { get; private set; }
        public DateTimeOffset? NowUtc { get; private set; }
        public bool CancellationObserved { get; private set; }
        public TaskCompletionSource<bool> FirstCall { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> SecondCall { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<WorkflowInboxRecordOutcome> RecordAsync(WorkflowInboxMessage message, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<WorkflowInboxMessage>> ClaimBatchAsync(
            int batchSize, DateTimeOffset nowUtc, DateTimeOffset leaseExpiresAtUtc,
            int maxAttempts, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<bool> MarkProcessedAsync(Guid eventId, Guid leaseToken, DateTimeOffset processedAtUtc, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<bool> ScheduleRetryAsync(
            Guid eventId, Guid leaseToken, DateTimeOffset nextAttemptAtUtc,
            string error, int maxAttempts, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<bool> MoveToDeadLetterAsync(Guid eventId, Guid leaseToken, string error, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<bool> ReplayDeadLetterAsync(Guid eventId, DateTimeOffset replayedAtUtc, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<int> ReapExpiredLeasesAsync(
            int batchSize, int maxAttempts, DateTimeOffset nowUtc, CancellationToken cancellationToken)
        {
            ReapCalls++;
            BatchSize = batchSize;
            MaxAttempts = maxAttempts;
            NowUtc = nowUtc;
            if (ReapCalls == 1)
                FirstCall.TrySetResult(true);
            if (ReapCalls == 2)
                SecondCall.TrySetResult(true);

            if (BlockUntilCancelled)
                return WaitForCancellationAsync(cancellationToken);

            if (ThrowOnFirstCall && ReapCalls == 1)
                throw new InvalidOperationException("simulated reaper failure");

            return Task.FromResult(0);
        }

        private async Task<int> WaitForCancellationAsync(CancellationToken cancellationToken)
        {
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                return 0;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                CancellationObserved = true;
                throw;
            }
        }

        public Task<WorkflowInboxRejectionOutcome> ProcessRejectionAsync(
            int contractId, Guid workflowInstanceId, DateTimeOffset rejectedAtUtc,
            Guid rejectedByUserId, Guid eventId, Guid leaseToken,
            DateTimeOffset processedAtUtc, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<WorkflowInboxStageChangeOutcome> ProcessStageChangeAsync(
            int contractId, Guid workflowInstanceId, string currentNodeCode,
            Guid eventId, Guid leaseToken, DateTimeOffset processedAtUtc,
            CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<WorkflowInboxCompletionOutcome> ProcessCompletionAsync(
            int contractId, Guid workflowInstanceId, DateTimeOffset completedAtUtc,
            Guid eventId, Guid leaseToken, DateTimeOffset processedAtUtc,
            CancellationToken cancellationToken)
            => throw new NotSupportedException();
    }
}
