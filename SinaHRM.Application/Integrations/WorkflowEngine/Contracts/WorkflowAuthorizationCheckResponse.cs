namespace SinaHRM.Application.Integrations.WorkflowEngine.Contracts;

public sealed record WorkflowAuthorizationCheckResponse(
    bool IsAllowed,
    string ReasonCode,
    string Message);