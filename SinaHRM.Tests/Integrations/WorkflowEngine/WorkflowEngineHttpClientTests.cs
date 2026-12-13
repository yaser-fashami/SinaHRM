using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using SinaHRM.Application.Integrations.WorkflowEngine.Contracts;
using SinaHRM.Infrastracture.Data.Sql.Integrations.WorkflowEngine;
using Xunit;

namespace SinaHRM.Tests.Integrations.WorkflowEngine;

public sealed class WorkflowEngineHttpClientTests
{
    [Fact]
    public async Task StartAsync_Development_ShouldSendExpectedRequestAndReturnWorkflowId()
    {
        var workflowInstanceId = Guid.NewGuid();
        HttpRequestMessage? capturedRequest = null;
        string? capturedBody = null;

        var handler = new StubHttpMessageHandler(async (request, cancellationToken) =>
        {
            capturedRequest = request;
            capturedBody = await request.Content!.ReadAsStringAsync(cancellationToken);

            return JsonResponse(HttpStatusCode.OK, new { id = workflowInstanceId });
        });

        var client = CreateClient(handler, CreateConfiguration(
            ("WorkflowIntegration:WorkflowEngine:BaseUrl", "https://workflow.example.test"),
            ("Authentication:DevelopmentBearerToken", "test-token")));

        var result = await client.StartAsync(CreateRequest(), CancellationToken.None);

        Assert.Equal(workflowInstanceId, result);
        Assert.NotNull(capturedRequest);
        Assert.Equal(HttpMethod.Post, capturedRequest.Method);
        Assert.Equal(
            "https://workflow.example.test/api/v1/workflows/start",
            capturedRequest.RequestUri!.ToString());
        Assert.Equal("Bearer", capturedRequest.Headers.Authorization!.Scheme);
        Assert.Equal("test-token", capturedRequest.Headers.Authorization.Parameter);

        using var body = JsonDocument.Parse(capturedBody!);
        Assert.Equal("CONTRACT_APPROVAL", body.RootElement.GetProperty("workflowDefinitionCode").GetString());
        Assert.Equal("EmploymentContract", body.RootElement.GetProperty("businessType").GetString());
        Assert.Equal("42", body.RootElement.GetProperty("businessReference").GetString());
        Assert.Equal("employment-contract:42:workflow-start:v1",
            body.RootElement.GetProperty("idempotencyKey").GetString());
        Assert.Equal(1, body.RootElement.GetProperty("contractSchemaVersion").GetInt32());
    }

    [Fact]
    public async Task StartAsync_DevelopmentWithoutBearerToken_ShouldThrowBeforeSendingRequest()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            throw new InvalidOperationException("The HTTP handler must not be called."));

        var client = CreateClient(handler, CreateConfiguration(
            ("WorkflowIntegration:WorkflowEngine:BaseUrl", "https://workflow.example.test")));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.StartAsync(CreateRequest(), CancellationToken.None));

        Assert.Contains("DevelopmentBearerToken", exception.Message);
    }

    [Fact]
    public async Task StartAsync_NonSuccessResponse_ShouldThrowHttpRequestException()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));

        var client = CreateClient(handler, CreateConfiguration(
            ("WorkflowIntegration:WorkflowEngine:BaseUrl", "https://workflow.example.test"),
            ("Authentication:DevelopmentBearerToken", "test-token")));

        await Assert.ThrowsAsync<HttpRequestException>(
            () => client.StartAsync(CreateRequest(), CancellationToken.None));
    }

    [Fact]
    public async Task StartAsync_EmptyWorkflowInstanceId_ShouldThrowInvalidOperationException()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(JsonResponse(HttpStatusCode.OK, new { id = Guid.Empty })));

        var client = CreateClient(handler, CreateConfiguration(
            ("WorkflowIntegration:WorkflowEngine:BaseUrl", "https://workflow.example.test"),
            ("Authentication:DevelopmentBearerToken", "test-token")));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.StartAsync(CreateRequest(), CancellationToken.None));
    }

    [Fact]
    public async Task StartAsync_Production_ShouldNotUseDevelopmentBearerAuthentication()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            throw new InvalidOperationException("The HTTP handler must not be called."));

        var client = CreateClient(
            handler,
            CreateConfiguration(("WorkflowIntegration:WorkflowEngine:BaseUrl", "https://workflow.example.test")),
            Environments.Production);

        await Assert.ThrowsAsync<NotSupportedException>(
            () => client.StartAsync(CreateRequest(), CancellationToken.None));
    }

    [Fact]
    public async Task GetTasksAsync_Development_ShouldSendExpectedRequestAndDeserializeTasks()
    {
        var workflowInstanceId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var nodeId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var departmentId = Guid.NewGuid();
        var completedBy = Guid.NewGuid();
        var dueDate = new DateTimeOffset(2026, 12, 14, 10, 30, 0, TimeSpan.FromHours(3.5));
        var completedAt = new DateTimeOffset(2026, 12, 13, 9, 15, 0, TimeSpan.Zero);
        HttpRequestMessage? capturedRequest = null;

        var handler = new StubHttpMessageHandler((request, _) =>
        {
            capturedRequest = request;
            return Task.FromResult(JsonResponse(HttpStatusCode.OK, new object[]
            {
                new
                {
                    id = taskId,
                    workflowInstanceId,
                    nodeId,
                    nodeCode = "MANAGER_APPROVAL",
                    nodeName = "Manager approval",
                    type = "Approval",
                    status = "Completed",
                    assignmentType = "User",
                    assignedUserId = actorId,
                    assignedRole = "HRManager",
                    assignedDepartmentId = departmentId,
                    dueDate,
                    completedAt,
                    completedBy,
                    availableActions = new[] { "Approve", "Reject" }
                },
                new
                {
                    id = Guid.NewGuid(),
                    workflowInstanceId,
                    nodeId,
                    nodeCode = "CEO_APPROVAL",
                    nodeName = (string?)null,
                    type = "Approval",
                    status = "Pending",
                    assignmentType = "User",
                    assignedUserId = actorId,
                    assignedRole = (string?)null,
                    assignedDepartmentId = (Guid?)null,
                    dueDate = (DateTimeOffset?)null,
                    completedAt = (DateTimeOffset?)null,
                    completedBy = (Guid?)null,
                    availableActions = Array.Empty<string>()
                }
            }));
        });

        var client = CreateClient(handler, CreateConfiguration(
            ("WorkflowIntegration:WorkflowEngine:BaseUrl", "https://workflow.example.test"),
            ("Authentication:DevelopmentBearerToken", "test-token")));

        var tasks = await client.GetTasksAsync(workflowInstanceId, CancellationToken.None);

        Assert.NotNull(capturedRequest);
        Assert.Equal(HttpMethod.Get, capturedRequest.Method);
        Assert.Equal(
            $"https://workflow.example.test/api/v1/workflows/{workflowInstanceId:D}/tasks",
            capturedRequest.RequestUri!.ToString());
        Assert.Equal("Bearer", capturedRequest.Headers.Authorization!.Scheme);
        Assert.Equal("test-token", capturedRequest.Headers.Authorization.Parameter);

        Assert.Equal(2, tasks.Count);
        var task = tasks.First();
        Assert.Equal(taskId, task.Id);
        Assert.Equal(workflowInstanceId, task.WorkflowInstanceId);
        Assert.Equal(nodeId, task.NodeId);
        Assert.Equal("MANAGER_APPROVAL", task.NodeCode);
        Assert.Equal("Manager approval", task.NodeName);
        Assert.Equal("Approval", task.Type);
        Assert.Equal("Completed", task.Status);
        Assert.Equal("User", task.AssignmentType);
        Assert.Equal(actorId, task.AssignedUserId);
        Assert.Equal("HRManager", task.AssignedRole);
        Assert.Equal(departmentId, task.AssignedDepartmentId);
        Assert.Equal(dueDate, task.DueDate);
        Assert.Equal(completedAt, task.CompletedAt);
        Assert.Equal(completedBy, task.CompletedBy);
        Assert.Equal(new[] { "Approve", "Reject" }, task.AvailableActions);

        var pendingTask = tasks.Last();
        Assert.Null(pendingTask.NodeName);
        Assert.Null(pendingTask.AssignedRole);
        Assert.Null(pendingTask.AssignedDepartmentId);
        Assert.Null(pendingTask.DueDate);
        Assert.Null(pendingTask.CompletedAt);
        Assert.Null(pendingTask.CompletedBy);
        Assert.Empty(pendingTask.AvailableActions);
    }

    [Fact]
    public async Task GetTasksAsync_EmptyWorkflowInstanceId_ShouldThrowBeforeSendingRequest()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            throw new InvalidOperationException("The HTTP handler must not be called."));

        var client = CreateClient(handler, CreateConfiguration(
            ("WorkflowIntegration:WorkflowEngine:BaseUrl", "https://workflow.example.test"),
            ("Authentication:DevelopmentBearerToken", "test-token")));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.GetTasksAsync(Guid.Empty, CancellationToken.None));
    }

    [Fact]
    public async Task CheckAuthorizationAsync_Development_ShouldSendExpectedRequestAndDeserializeDecision()
    {
        var workflowInstanceId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var actorUserId = Guid.NewGuid();
        HttpRequestMessage? capturedRequest = null;
        string? capturedBody = null;

        var handler = new StubHttpMessageHandler(async (request, cancellationToken) =>
        {
            capturedRequest = request;
            capturedBody = await request.Content!.ReadAsStringAsync(cancellationToken);
            return JsonResponse(HttpStatusCode.OK, new
            {
                isAllowed = false,
                reasonCode = "NOT_ASSIGNED",
                message = "Actor is not assigned to this task."
            });
        });

        var client = CreateClient(handler, CreateConfiguration(
            ("WorkflowIntegration:WorkflowEngine:BaseUrl", "https://workflow.example.test"),
            ("Authentication:DevelopmentBearerToken", "test-token")));

        var result = await client.CheckAuthorizationAsync(
            workflowInstanceId,
            new CheckWorkflowAuthorizationRequest
            {
                TaskId = taskId,
                Action = "Approve",
                ActorUserId = actorUserId
            },
            CancellationToken.None);

        Assert.NotNull(capturedRequest);
        Assert.Equal(HttpMethod.Post, capturedRequest.Method);
        Assert.Equal(
            $"https://workflow.example.test/api/v1/workflows/{workflowInstanceId:D}/authorization-check",
            capturedRequest.RequestUri!.ToString());
        Assert.Equal("Bearer", capturedRequest.Headers.Authorization!.Scheme);
        Assert.Equal("test-token", capturedRequest.Headers.Authorization.Parameter);

        using var body = JsonDocument.Parse(capturedBody!);
        Assert.Equal(taskId, body.RootElement.GetProperty("taskId").GetGuid());
        Assert.Equal("Approve", body.RootElement.GetProperty("action").GetString());
        Assert.Equal(actorUserId, body.RootElement.GetProperty("actorUserId").GetGuid());

        Assert.False(result.IsAllowed);
        Assert.Equal("NOT_ASSIGNED", result.ReasonCode);
        Assert.Equal("Actor is not assigned to this task.", result.Message);
    }

    [Fact]
    public async Task CheckAuthorizationAsync_InvalidArguments_ShouldThrowBeforeSendingRequest()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            throw new InvalidOperationException("The HTTP handler must not be called."));
        var client = CreateClient(handler, CreateConfiguration(
            ("WorkflowIntegration:WorkflowEngine:BaseUrl", "https://workflow.example.test"),
            ("Authentication:DevelopmentBearerToken", "test-token")));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.CheckAuthorizationAsync(
                Guid.Empty,
                new CheckWorkflowAuthorizationRequest
                {
                    TaskId = Guid.NewGuid(),
                    Action = "Approve",
                    ActorUserId = Guid.NewGuid()
                },
                CancellationToken.None));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.CheckAuthorizationAsync(
                Guid.NewGuid(),
                new CheckWorkflowAuthorizationRequest
                {
                    TaskId = Guid.Empty,
                    Action = "Approve",
                    ActorUserId = Guid.NewGuid()
                },
                CancellationToken.None));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.CheckAuthorizationAsync(
                Guid.NewGuid(),
                new CheckWorkflowAuthorizationRequest
                {
                    TaskId = Guid.NewGuid(),
                    Action = "Approve",
                    ActorUserId = Guid.Empty
                },
                CancellationToken.None));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.CheckAuthorizationAsync(
                Guid.NewGuid(),
                new CheckWorkflowAuthorizationRequest
                {
                    TaskId = Guid.NewGuid(),
                    Action = " ",
                    ActorUserId = Guid.NewGuid()
                },
                CancellationToken.None));
    }

    [Fact]
    public async Task ExecuteActionAsync_Development_ShouldSendExpectedRequest()
    {
        var workflowInstanceId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var actorUserId = Guid.NewGuid();
        var actionRequestId = Guid.NewGuid();
        HttpRequestMessage? capturedRequest = null;
        string? capturedBody = null;

        var handler = new StubHttpMessageHandler(async (request, cancellationToken) =>
        {
            capturedRequest = request;
            capturedBody = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var client = CreateClient(handler, CreateConfiguration(
            ("WorkflowIntegration:WorkflowEngine:BaseUrl", "https://workflow.example.test"),
            ("Authentication:DevelopmentBearerToken", "test-token")));

        await client.ExecuteActionAsync(
            workflowInstanceId,
            new ExecuteWorkflowActionRequest
                {
                    ActionRequestId = Guid.NewGuid(),
 ActionRequestId = actionRequestId,
                TaskId = taskId,
                Action = "Reject",
                ActorUserId = actorUserId
            },
            CancellationToken.None);

        Assert.NotNull(capturedRequest);
        Assert.Equal(HttpMethod.Post, capturedRequest.Method);
        Assert.Equal(
            $"https://workflow.example.test/api/v1/workflows/{workflowInstanceId:D}/actions",
            capturedRequest.RequestUri!.ToString());
        Assert.Equal("Bearer", capturedRequest.Headers.Authorization!.Scheme);
        Assert.Equal("test-token", capturedRequest.Headers.Authorization.Parameter);

        using var body = JsonDocument.Parse(capturedBody!);
        Assert.Equal(actionRequestId, body.RootElement.GetProperty("actionRequestId").GetGuid());
        Assert.Equal(taskId, body.RootElement.GetProperty("taskId").GetGuid());
        Assert.Equal("Reject", body.RootElement.GetProperty("action").GetString());
        Assert.Equal(actorUserId, body.RootElement.GetProperty("actorUserId").GetGuid());
        Assert.False(body.RootElement.TryGetProperty("rejectionReason", out _));
    }

    [Fact]
    public async Task ExecuteActionAsync_InvalidArguments_ShouldThrowBeforeSendingRequest()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            throw new InvalidOperationException("The HTTP handler must not be called."));
        var client = CreateClient(handler, CreateConfiguration(
            ("WorkflowIntegration:WorkflowEngine:BaseUrl", "https://workflow.example.test"),
            ("Authentication:DevelopmentBearerToken", "test-token")));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.ExecuteActionAsync(
                Guid.Empty,
                new ExecuteWorkflowActionRequest
                {
                    ActionRequestId = Guid.NewGuid(),
TaskId = Guid.NewGuid(),
                    Action = "Approve",
                    ActorUserId = Guid.NewGuid()
                },
                CancellationToken.None));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.ExecuteActionAsync(
                Guid.NewGuid(),
                new ExecuteWorkflowActionRequest
                {
                    ActionRequestId = Guid.NewGuid(),
TaskId = Guid.Empty,
                    Action = "Approve",
                    ActorUserId = Guid.NewGuid()
                },
                CancellationToken.None));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.ExecuteActionAsync(
                Guid.NewGuid(),
                new ExecuteWorkflowActionRequest
                {
                    ActionRequestId = Guid.NewGuid(),
TaskId = Guid.NewGuid(),
                    Action = " ",
                    ActorUserId = Guid.NewGuid()
                },
                CancellationToken.None));
    }

    [Fact]
    public async Task ExecuteActionAsync_EmptyActorUserId_ShouldThrowBeforeSendingRequest()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            throw new InvalidOperationException("The HTTP handler must not be called."));

        var client = CreateClient(handler, CreateConfiguration(
            ("WorkflowIntegration:WorkflowEngine:BaseUrl", "https://workflow.example.test"),
            ("Authentication:DevelopmentBearerToken", "test-token")));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.ExecuteActionAsync(
                Guid.NewGuid(),
                new ExecuteWorkflowActionRequest
                {
                    ActionRequestId = Guid.NewGuid(),
TaskId = Guid.NewGuid(),
                    Action = "Reject",
                    ActorUserId = Guid.Empty
                },
                CancellationToken.None));
    }

    private static WorkflowEngineHttpClient CreateClient(
        HttpMessageHandler handler,
        IConfiguration configuration,
        string environmentName = "Development")
    {
        var httpClient = new HttpClient(handler);
        return new WorkflowEngineHttpClient(
            httpClient,
            configuration,
            new TestHostEnvironment(environmentName));
    }

    private static IConfiguration CreateConfiguration(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.ToDictionary(x => x.Key, x => (string?)x.Value))
            .Build();

    private static StartContractWorkflowRequest CreateRequest() =>
        new()
        {
            WorkflowDefinitionCode = "CONTRACT_APPROVAL",
            BusinessType = "EmploymentContract",
            BusinessReference = "42",
            CorrelationId = "employment-contract:42:workflow-start-correlation:v1",
            IdempotencyKey = "employment-contract:42:workflow-start:v1",
            ContractSchemaVersion = 1
        };

    private static HttpResponseMessage JsonResponse(HttpStatusCode statusCode, object body) =>
        new(statusCode)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(body),
                Encoding.UTF8,
                "application/json")
        };

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _send;

        public StubHttpMessageHandler(
            Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        {
            _send = send;
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            _send(request, cancellationToken);
    }

    private sealed class TestHostEnvironment : IHostEnvironment
    {
        public TestHostEnvironment(string environmentName)
        {
            EnvironmentName = environmentName;
        }

        public string EnvironmentName { get; set; }
        public string ApplicationName { get; set; } = "SinaHRM.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
