namespace SinaHRM.Application.Integrations.WorkflowEngine.Contracts;

public sealed record ExecuteWorkflowActionRequest
{
    public required Guid TaskId { get; init; }

    public required string Action { get; init; }

    public required Guid ActorUserId { get; init; }
}
