namespace SinaHRM.Application.Integrations.WorkflowEngine.Contracts;

/// <summary>
/// Narrow persistence projection used to resolve a contract's WorkflowEngine instance.
/// </summary>
public sealed record ContractWorkflowReference(
    int ContractId,
    Guid? WorkflowInstanceId);
