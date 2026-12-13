using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using SinaHRM.Application.Integrations.WorkflowEngine.Contracts;
using SinaHRM.Application.Integrations.WorkflowEngine.Interfaces;

namespace SinaHRM.Infrastracture.Data.Sql.Integrations.WorkflowEngine;

public sealed class WorkflowEngineHttpClient : IWorkflowEngineGateway
{
    private readonly HttpClient _httpClient;
    private readonly IConfiguration _configuration;
    private readonly IHostEnvironment _environment;

    public WorkflowEngineHttpClient(
        HttpClient httpClient,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        _httpClient = httpClient;
        _configuration = configuration;
        _environment = environment;
        _httpClient.Timeout = TimeSpan.FromSeconds(30);
    }

    public async Task<Guid> StartAsync(
        StartContractWorkflowRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var message = CreateAuthenticatedRequest(
            HttpMethod.Post,
            "/api/v1/workflows/start");

        message.Content = JsonContent.Create(request);

        using var response = await _httpClient.SendAsync(
            message,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        response.EnsureSuccessStatusCode();

        var result = await response.Content.ReadFromJsonAsync<WorkflowStartResponse>(
            cancellationToken: cancellationToken);

        if (result is null || result.Id == Guid.Empty)
            throw new InvalidOperationException("WorkflowEngine returned an invalid start response.");

        return result.Id;
    }

    public async Task<IReadOnlyCollection<WorkflowTaskResponse>> GetTasksAsync(
        Guid workflowInstanceId,
        CancellationToken cancellationToken)
    {
        if (workflowInstanceId == Guid.Empty)
            throw new ArgumentException("WorkflowInstanceId is required.", nameof(workflowInstanceId));

        using var message = CreateAuthenticatedRequest(
            HttpMethod.Get,
            $"/api/v1/workflows/{workflowInstanceId:D}/tasks");

        using var response = await _httpClient.SendAsync(
            message,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        response.EnsureSuccessStatusCode();

        var tasks = await response.Content.ReadFromJsonAsync<List<WorkflowTaskResponse>>(
            cancellationToken: cancellationToken);

        return tasks ?? throw new InvalidOperationException(
            "WorkflowEngine returned an invalid task-list response.");
    }

    public async Task<WorkflowAuthorizationCheckResponse> CheckAuthorizationAsync(
        Guid workflowInstanceId,
        CheckWorkflowAuthorizationRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (workflowInstanceId == Guid.Empty)
            throw new ArgumentException("WorkflowInstanceId is required.", nameof(workflowInstanceId));
        if (request.TaskId == Guid.Empty)
            throw new ArgumentException("TaskId is required.", nameof(request));
        if (request.ActorUserId == Guid.Empty)
            throw new ArgumentException("ActorUserId is required.", nameof(request));
        if (string.IsNullOrWhiteSpace(request.Action))
            throw new ArgumentException("Action is required.", nameof(request));

        using var message = CreateAuthenticatedRequest(
            HttpMethod.Post,
            $"/api/v1/workflows/{workflowInstanceId:D}/authorization-check");

        message.Content = JsonContent.Create(request);

        using var response = await _httpClient.SendAsync(
            message,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        response.EnsureSuccessStatusCode();

        return await response.Content.ReadFromJsonAsync<WorkflowAuthorizationCheckResponse>(
                   cancellationToken: cancellationToken)
               ?? throw new InvalidOperationException(
                   "WorkflowEngine returned an invalid authorization-check response.");
    }

    public async Task ExecuteActionAsync(
        Guid workflowInstanceId,
        ExecuteWorkflowActionRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.ActionRequestId == Guid.Empty)
            throw new ArgumentException("ActionRequestId is required.", nameof(request));
        if (workflowInstanceId == Guid.Empty)
            throw new ArgumentException("WorkflowInstanceId is required.", nameof(workflowInstanceId));
        if (request.TaskId == Guid.Empty)
            throw new ArgumentException("TaskId is required.", nameof(request));
        if (request.ActorUserId == Guid.Empty)
            throw new ArgumentException("ActorUserId is required.", nameof(request));
        if (string.IsNullOrWhiteSpace(request.Action))
            throw new ArgumentException("Action is required.", nameof(request));

        using var message = CreateAuthenticatedRequest(
            HttpMethod.Post,
            $"/api/v1/workflows/{workflowInstanceId:D}/actions");

        message.Content = JsonContent.Create(request);

        using var response = await _httpClient.SendAsync(
            message,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        response.EnsureSuccessStatusCode();
    }

    private HttpRequestMessage CreateAuthenticatedRequest(HttpMethod method, string relativePath)
    {
        var baseUrl = _configuration["WorkflowIntegration:WorkflowEngine:BaseUrl"];
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri) ||
            (baseUri.Scheme != Uri.UriSchemeHttps && !_environment.IsDevelopment()))
        {
            throw new InvalidOperationException(
                "A valid HTTPS WorkflowIntegration:WorkflowEngine:BaseUrl must be configured.");
        }

        var message = new HttpRequestMessage(method, new Uri(baseUri, relativePath));

        if (_environment.IsDevelopment())
        {
            var developmentToken = _configuration["Authentication:DevelopmentBearerToken"];
            if (string.IsNullOrWhiteSpace(developmentToken))
            {
                message.Dispose();
                throw new InvalidOperationException(
                    "Authentication:DevelopmentBearerToken must be configured for Development WorkflowEngine calls.");
            }

            message.Headers.Authorization =
                new AuthenticationHeaderValue("Bearer", developmentToken);
        }
        else
        {
            message.Dispose();
            throw new NotSupportedException(
                "Production WorkflowEngine service authentication is not configured. Implement the approved service-to-service JWT/client-credentials flow before enabling this integration.");
        }

        return message;
    }
}