namespace SinaHRM.Application.Integrations.WorkflowEngine.Contracts;

public enum WorkflowInboxStageChangeOutcome
{
    Processed = 1,
    AlreadyAdvanced = 2,
    InvalidContractState = 3,
    LeaseLost = 4
}
