using SinaHRM.Application.Integrations.WorkflowEngine.Contracts;

namespace SinaHRM.Application.Integrations.WorkflowEngine.Interfaces;

public interface IWorkflowEngineGateway
{
    Task<Guid> StartAsync(
        StartContractWorkflowRequest request,
        CancellationToken cancellationToken);

    Task<IReadOnlyCollection<WorkflowTaskResponse>> GetTasksAsync(
        Guid workflowInstanceId,
        CancellationToken cancellationToken);

    Task<WorkflowAuthorizationCheckResponse> CheckAuthorizationAsync(
        Guid workflowInstanceId,
        CheckWorkflowAuthorizationRequest request,
        CancellationToken cancellationToken);

    Task ExecuteActionAsync(
        Guid workflowInstanceId,
        ExecuteWorkflowActionRequest request,
        CancellationToken cancellationToken);
}

public interface IContractWorkflowService
{
    Task<SinaHRM.Domain.Common.Result<Guid>> StartForDraftContractAsync(
        int contractId,
        CancellationToken cancellationToken);

    Task<SinaHRM.Domain.Common.Result<IReadOnlyCollection<WorkflowTaskResponse>>> GetTasksForContractAsync(
        int contractId,
        CancellationToken cancellationToken);

    Task<SinaHRM.Domain.Common.Result<WorkflowAuthorizationCheckResponse>> CheckAuthorizationForContractAsync(
        int contractId,
        Guid taskId,
        string action,
        Guid actorUserId,
        CancellationToken cancellationToken);

    Task<SinaHRM.Domain.Common.Result> ExecuteActionForContractAsync(
        int contractId,
        Guid taskId,
        string action,
        Guid actorUserId,
        int? rejectionReasonId,
        string? otherReasonText,
        CancellationToken cancellationToken,
        Guid? actionRequestId = null);
}