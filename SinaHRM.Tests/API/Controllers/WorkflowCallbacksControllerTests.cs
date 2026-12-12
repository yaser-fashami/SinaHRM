using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using SinaHRM.API.Controllers;
using SinaHRM.Application.Abstractions.Persistence;
using SinaHRM.Application.Integrations.WorkflowEngine.Contracts;
using SinaHRM.Application.Integrations.WorkflowEngine.Services;
using SinaHRM.Domain.Entities;
using Xunit;

namespace SinaHRM.Tests.API.Controllers;

public sealed class WorkflowCallbacksControllerTests
{
    private const string DevelopmentToken = "test-development-token";

    [Theory]
    [InlineData(WorkflowInboxRecordOutcome.Accepted)]
    [InlineData(WorkflowInboxRecordOutcome.Duplicate)]
    public async Task ReceiveStageChangedAsync_AcceptedOrDuplicateEvent_ShouldReturnAccepted(
        WorkflowInboxRecordOutcome repositoryOutcome)
    {
        var repository = new FakeWorkflowInboxRepository { RecordOutcome = repositoryOutcome };
        var controller = CreateAuthenticatedController(repository);
        var message = new WorkflowStageChangedEvent
        {
            EventId = Guid.NewGuid(),
            WorkflowInstanceId = Guid.NewGuid(),
            BusinessType = "EmploymentContract",
            BusinessReference = "123",
            CurrentNodeCode = "SIGN",
            OccurredAtUtc = DateTimeOffset.UtcNow
        };

        var result = await controller.ReceiveStageChangedAsync(message, CancellationToken.None);

        Assert.IsType<AcceptedResult>(result);
        Assert.Equal(1, repository.RecordCalls);
        Assert.Equal(message.EventId, repository.RecordedMessage?.EventId);
        Assert.Equal("workflow.stage-changed.v1", repository.RecordedMessage?.EventType);
        Assert.Contains(message.WorkflowInstanceId.ToString(), repository.RecordedMessage?.PayloadJson);
    }

    [Fact]
    public async Task ReceiveStageChangedAsync_NonDevelopmentEnvironment_ShouldReturnServiceUnavailable()
    {
        var repository = new FakeWorkflowInboxRepository();
        var controller = CreateController(repository, isDevelopment: false, DevelopmentToken);

        var result = await controller.ReceiveStageChangedAsync(CreateValidStageChangedEvent(), CancellationToken.None);

        Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, ((ObjectResult)result).StatusCode);
        Assert.Equal(0, repository.RecordCalls);
    }

    [Fact]
    public async Task ReceiveStageChangedAsync_MissingBearerToken_ShouldReturnUnauthorized()
    {
        var repository = new FakeWorkflowInboxRepository();
        var controller = CreateController(repository, isDevelopment: true, DevelopmentToken);

        var result = await controller.ReceiveStageChangedAsync(CreateValidStageChangedEvent(), CancellationToken.None);

        Assert.IsType<UnauthorizedResult>(result);
        Assert.Equal(0, repository.RecordCalls);
    }

    [Fact]
    public async Task ReceiveStageChangedAsync_NonUtcTimestamp_ShouldReturnBadRequest()
    {
        var repository = new FakeWorkflowInboxRepository();
        var controller = CreateAuthenticatedController(repository);
        var message = CreateValidStageChangedEvent() with
        {
            OccurredAtUtc = new DateTimeOffset(2026, 12, 1, 13, 30, 0, TimeSpan.FromHours(3))
        };

        var result = await controller.ReceiveStageChangedAsync(message, CancellationToken.None);

        var response = Assert.IsType<BadRequestObjectResult>(result);
        var problem = Assert.IsType<ProblemDetails>(response.Value);
        Assert.Contains("must be UTC", problem.Detail);
        Assert.Equal(0, repository.RecordCalls);
    }

    [Theory]
    [InlineData(WorkflowInboxRecordOutcome.Accepted)]
    [InlineData(WorkflowInboxRecordOutcome.Duplicate)]
    public async Task ReceiveRejectedAsync_AcceptedOrDuplicateEvent_ShouldReturnAccepted(
        WorkflowInboxRecordOutcome repositoryOutcome)
    {
        var repository = new FakeWorkflowInboxRepository { RecordOutcome = repositoryOutcome };
        var controller = CreateAuthenticatedController(repository);
        var message = new WorkflowRejectedEvent
        {
            EventId = Guid.NewGuid(),
            WorkflowInstanceId = Guid.NewGuid(),
            BusinessType = "EmploymentContract",
            BusinessReference = "123",
            RejectedAtUtc = DateTimeOffset.UtcNow,
            RejectedByUserId = Guid.NewGuid()
        };

        var result = await controller.ReceiveRejectedAsync(message, CancellationToken.None);

        Assert.IsType<AcceptedResult>(result);
        Assert.Equal(1, repository.RecordCalls);
        Assert.Equal(message.EventId, repository.RecordedMessage?.EventId);
        Assert.Contains(message.RejectedByUserId.ToString(), repository.RecordedMessage?.PayloadJson);
    }

    [Fact]
    public async Task ReceiveCompletedAsync_NonDevelopmentEnvironment_ShouldReturnServiceUnavailable()
    {
        var repository = new FakeWorkflowInboxRepository();
        var controller = CreateController(repository, isDevelopment: false, DevelopmentToken);

        var result = await controller.ReceiveCompletedAsync(CreateValidEvent(), CancellationToken.None);

        var response = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, response.StatusCode);
        Assert.Equal(0, repository.RecordCalls);
    }

    [Fact]
    public async Task ReceiveCompletedAsync_MissingBearerToken_ShouldReturnUnauthorized()
    {
        var repository = new FakeWorkflowInboxRepository();
        var controller = CreateController(repository, isDevelopment: true, DevelopmentToken);

        var result = await controller.ReceiveCompletedAsync(CreateValidEvent(), CancellationToken.None);

        Assert.IsType<UnauthorizedResult>(result);
        Assert.Equal(0, repository.RecordCalls);
    }

    [Theory]
    [InlineData("Basic test-development-token")]
    [InlineData("Bearer wrong-token")]
    [InlineData("Bearer ")]
    public async Task ReceiveCompletedAsync_InvalidAuthorizationHeader_ShouldReturnUnauthorized(string authorization)
    {
        var repository = new FakeWorkflowInboxRepository();
        var controller = CreateController(repository, isDevelopment: true, DevelopmentToken);
        controller.HttpContext.Request.Headers.Authorization = authorization;

        var result = await controller.ReceiveCompletedAsync(CreateValidEvent(), CancellationToken.None);

        Assert.IsType<UnauthorizedResult>(result);
        Assert.Equal(0, repository.RecordCalls);
    }

    [Fact]
    public async Task ReceiveCompletedAsync_DevelopmentTokenNotConfigured_ShouldReturnUnauthorized()
    {
        var repository = new FakeWorkflowInboxRepository();
        var controller = CreateController(repository, isDevelopment: true, expectedToken: null);
        controller.HttpContext.Request.Headers.Authorization = $"Bearer {DevelopmentToken}";

        var result = await controller.ReceiveCompletedAsync(CreateValidEvent(), CancellationToken.None);

        Assert.IsType<UnauthorizedResult>(result);
        Assert.Equal(0, repository.RecordCalls);
    }

    [Theory]
    [InlineData(WorkflowInboxRecordOutcome.Accepted)]
    [InlineData(WorkflowInboxRecordOutcome.Duplicate)]
    public async Task ReceiveCompletedAsync_AcceptedOrDuplicateEvent_ShouldReturnAccepted(
        WorkflowInboxRecordOutcome repositoryOutcome)
    {
        var repository = new FakeWorkflowInboxRepository { RecordOutcome = repositoryOutcome };
        var controller = CreateAuthenticatedController(repository);

        var message = CreateValidEvent();
        var result = await controller.ReceiveCompletedAsync(message, CancellationToken.None);

        Assert.IsType<AcceptedResult>(result);
        Assert.Equal(1, repository.RecordCalls);
        Assert.Equal(message.EventId, repository.RecordedMessage?.EventId);
        Assert.Contains(message.WorkflowInstanceId.ToString(), repository.RecordedMessage?.PayloadJson);
    }

    [Fact]
    public async Task ReceiveCompletedAsync_EventIdPayloadConflict_ShouldReturnConflict()
    {
        var repository = new FakeWorkflowInboxRepository
        {
            RecordOutcome = WorkflowInboxRecordOutcome.Conflict
        };
        var controller = CreateAuthenticatedController(repository);

        var result = await controller.ReceiveCompletedAsync(CreateValidEvent(), CancellationToken.None);

        var response = Assert.IsType<ConflictObjectResult>(result);
        var problem = Assert.IsType<ProblemDetails>(response.Value);
        Assert.Equal(StatusCodes.Status409Conflict, problem.Status);
        Assert.Equal(1, repository.RecordCalls);
    }

    [Fact]
    public async Task ReceiveCompletedAsync_InvalidEvent_ShouldReturnBadRequest()
    {
        var repository = new FakeWorkflowInboxRepository();
        var controller = CreateAuthenticatedController(repository);
        var invalidMessage = CreateValidEvent() with { EventId = Guid.Empty };

        var result = await controller.ReceiveCompletedAsync(invalidMessage, CancellationToken.None);

        var response = Assert.IsType<BadRequestObjectResult>(result);
        var problem = Assert.IsType<ProblemDetails>(response.Value);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.Status);
        Assert.Equal(0, repository.RecordCalls);
    }

    [Theory]
    [InlineData("document-1", null, "sha256:abc")]
    [InlineData("document-1", "v1", null)]
    [InlineData(null, "v1", "sha256:abc")]
    public async Task ReceiveCompletedAsync_PartialDocumentMetadata_ShouldReturnBadRequest(
        string? documentId,
        string? documentVersion,
        string? documentHash)
    {
        var repository = new FakeWorkflowInboxRepository();
        var controller = CreateAuthenticatedController(repository);
        var invalidMessage = CreateValidEvent() with
        {
            DocumentId = documentId,
            DocumentVersion = documentVersion,
            DocumentHash = documentHash
        };

        var result = await controller.ReceiveCompletedAsync(invalidMessage, CancellationToken.None);

        var response = Assert.IsType<BadRequestObjectResult>(result);
        var problem = Assert.IsType<ProblemDetails>(response.Value);
        Assert.Contains("provided together", problem.Detail);
        Assert.Equal(0, repository.RecordCalls);
    }

    [Fact]
    public async Task ReceiveCompletedAsync_NonUtcCompletionTimestamp_ShouldReturnBadRequest()
    {
        var repository = new FakeWorkflowInboxRepository();
        var controller = CreateAuthenticatedController(repository);
        var invalidMessage = CreateValidEvent() with
        {
            CompletedAtUtc = new DateTimeOffset(2026, 12, 1, 13, 30, 0, TimeSpan.FromHours(3))
        };

        var result = await controller.ReceiveCompletedAsync(invalidMessage, CancellationToken.None);

        var response = Assert.IsType<BadRequestObjectResult>(result);
        var problem = Assert.IsType<ProblemDetails>(response.Value);
        Assert.Contains("must be UTC", problem.Detail);
        Assert.Equal(0, repository.RecordCalls);
    }

    [Fact]
    public async Task ReceiveCompletedAsync_RepositoryArgumentException_ShouldReturnBadRequest()
    {
        var repository = new FakeWorkflowInboxRepository
        {
            RecordException = new ArgumentException("Invalid callback payload.")
        };
        var controller = CreateAuthenticatedController(repository);

        var result = await controller.ReceiveCompletedAsync(CreateValidEvent(), CancellationToken.None);

        var response = Assert.IsType<BadRequestObjectResult>(result);
        var problem = Assert.IsType<ProblemDetails>(response.Value);
        Assert.Equal("Invalid callback payload.", problem.Detail);
        Assert.Equal(1, repository.RecordCalls);
    }

    private static WorkflowCallbacksController CreateAuthenticatedController(
        FakeWorkflowInboxRepository repository)
    {
        var controller = CreateController(repository, isDevelopment: true, DevelopmentToken);
        controller.HttpContext.Request.Headers.Authorization = $"Bearer {DevelopmentToken}";
        return controller;
    }

    private static WorkflowCallbacksController CreateController(
        FakeWorkflowInboxRepository repository,
        bool isDevelopment,
        string? expectedToken)
    {
        var settings = expectedToken is null
            ? new Dictionary<string, string?>()
            : new Dictionary<string, string?>
            {
                ["Authentication:DevelopmentBearerToken"] = expectedToken
            };
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();

        var environment = new TestHostEnvironment
        {
            EnvironmentName = isDevelopment ? Environments.Development : Environments.Production
        };

        var controller = new WorkflowCallbacksController(
            new WorkflowInboxService(repository),
            configuration,
            environment)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext()
            }
        };

        return controller;
    }

    private static WorkflowStageChangedEvent CreateValidStageChangedEvent() => new()
    {
        EventId = Guid.NewGuid(),
        WorkflowInstanceId = Guid.NewGuid(),
        BusinessType = "EmploymentContract",
        BusinessReference = "123",
        CurrentNodeCode = "SIGN",
        OccurredAtUtc = DateTimeOffset.UtcNow
    };

    private static WorkflowCompletedEvent CreateValidEvent() => new()
    {
        EventId = Guid.NewGuid(),
        WorkflowInstanceId = Guid.NewGuid(),
        BusinessType = "EmploymentContract",
        BusinessReference = "123",
        CompletedAtUtc = DateTimeOffset.UtcNow
    };

    private sealed class TestHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "SinaHRM.API.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; }
            = new Microsoft.Extensions.FileProviders.NullFileProvider();
    }

    private sealed class FakeWorkflowInboxRepository : IWorkflowInboxRepository
    {
        public WorkflowInboxRecordOutcome RecordOutcome { get; init; }
            = WorkflowInboxRecordOutcome.Accepted;
        public Exception? RecordException { get; init; }
        public int RecordCalls { get; private set; }
        public WorkflowInboxMessage? RecordedMessage { get; private set; }

        public Task<WorkflowInboxRecordOutcome> RecordAsync(
            WorkflowInboxMessage message,
            CancellationToken cancellationToken)
        {
            RecordCalls++;
            RecordedMessage = message;

            if (RecordException is not null)
                throw RecordException;

            return Task.FromResult(RecordOutcome);
        }

        public Task<IReadOnlyList<WorkflowInboxMessage>> ClaimBatchAsync(
            int batchSize,
            DateTimeOffset nowUtc,
            DateTimeOffset leaseExpiresAtUtc,
            int maxAttempts,
            CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<bool> MarkProcessedAsync(
            Guid eventId,
            Guid leaseToken,
            DateTimeOffset processedAtUtc,
            CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<bool> ScheduleRetryAsync(
            Guid eventId,
            Guid leaseToken,
            DateTimeOffset nextAttemptAtUtc,
            string error,
            int maxAttempts,
            CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<bool> MoveToDeadLetterAsync(
            Guid eventId,
            Guid leaseToken,
            string error,
            CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<bool> ReplayDeadLetterAsync(
            Guid eventId,
            DateTimeOffset replayedAtUtc,
            CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<int> ReapExpiredLeasesAsync(
            int batchSize,
            int maxAttempts,
            DateTimeOffset nowUtc,
            CancellationToken cancellationToken)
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

        public Task<WorkflowInboxCompletionOutcome> ProcessCompletionAsync(
            int contractId,
            Guid workflowInstanceId,
            DateTimeOffset completedAtUtc,
            Guid eventId,
            Guid leaseToken,
            DateTimeOffset processedAtUtc,
            CancellationToken cancellationToken)
            => throw new NotSupportedException();
    }
}
