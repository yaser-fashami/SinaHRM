namespace SinaHRM.Application.Integrations.WorkflowEngine.Contracts;

/// <summary>
/// Read model for a task returned by WorkflowEngine.
/// AvailableActions is advisory only; WorkflowEngine remains authoritative for authorization.
/// </summary>
public sealed class WorkflowTaskResponse
{
    public Guid Id { get; init; }
    public Guid WorkflowInstanceId { get; init; }
    public Guid NodeId { get; init; }
    public string? NodeCode { get; init; }
    public string? NodeName { get; init; }
    public string Type { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string? AssignmentType { get; init; }
    public Guid? AssignedUserId { get; init; }
    public string? AssignedRole { get; init; }
    public Guid? AssignedDepartmentId { get; init; }
    public DateTimeOffset? DueDate { get; init; }
    public DateTimeOffset? CompletedAt { get; init; }
    public Guid? CompletedBy { get; init; }
    public IReadOnlyCollection<string> AvailableActions { get; init; } = [];
}
