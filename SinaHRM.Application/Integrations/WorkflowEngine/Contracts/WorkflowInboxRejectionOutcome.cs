namespace SinaHRM.Application.Integrations.WorkflowEngine.Contracts;

public enum WorkflowInboxRejectionOutcome
{
    Processed = 1,
    AlreadyRejected = 2,
    InvalidContractState = 3,
    LeaseLost = 4
}