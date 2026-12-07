using SinaHRM.Domain.Common;

namespace SinaHRM.Domain.Entities;

/// <summary>
/// Stores the reason selected before a workflow rejection action.
/// RejectedAtUtc and RejectedByUserId are populated only after the trusted WorkflowEngine callback.
/// </summary>
public sealed class EmploymentContractRejection : BaseEntity<int>
{
    public int EmploymentContractId { get; set; }
    public EmploymentContract EmploymentContract { get; set; } = null!;

    public int RejectionReasonId { get; set; }
    public ContractRejectionReason RejectionReason { get; set; } = null!;

    public string? OtherReasonText { get; set; }
    public Guid WorkflowInstanceId { get; set; }

    public DateTimeOffset? RejectedAtUtc { get; private set; }
    public Guid? RejectedByUserId { get; private set; }

    public void Complete(Guid workflowInstanceId, DateTimeOffset rejectedAtUtc, Guid rejectedByUserId)
    {
        if (workflowInstanceId == Guid.Empty)
            throw new ArgumentException("WorkflowInstanceId is required.", nameof(workflowInstanceId));
        if (rejectedByUserId == Guid.Empty)
            throw new ArgumentException("RejectedByUserId is required.", nameof(rejectedByUserId));
        if (rejectedAtUtc.Offset != TimeSpan.Zero)
            throw new ArgumentException("RejectedAtUtc must be UTC.", nameof(rejectedAtUtc));
        if (WorkflowInstanceId != workflowInstanceId)
            throw new InvalidOperationException("WorkflowInstanceId does not match the pending rejection.");
        if (RejectedAtUtc.HasValue || RejectedByUserId.HasValue)
            throw new InvalidOperationException("The rejection record has already been completed.");

        RejectedAtUtc = rejectedAtUtc;
        RejectedByUserId = rejectedByUserId;
        MarkAsModified();
    }
}