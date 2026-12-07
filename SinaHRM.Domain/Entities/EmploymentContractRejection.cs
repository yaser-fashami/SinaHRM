using SinaHRM.Domain.Common;

namespace SinaHRM.Domain.Entities;

/// <summary>
/// Stores the reason selected before a workflow rejection action.
/// RejectedAtUtc and RejectedByUserId are populated only after the trusted WorkflowEngine callback.
/// </summary>
public sealed class EmploymentContractRejection : BaseEntity<int>
{
    public int EmploymentContractId { get; private set; }
    public EmploymentContract EmploymentContract { get; private set; } = null!;

    public int RejectionReasonId { get; private set; }
    public ContractRejectionReason RejectionReason { get; private set; } = null!;

    public string? OtherReasonText { get; private set; }
    public Guid WorkflowInstanceId { get; private set; }

    public DateTimeOffset? RejectedAtUtc { get; private set; }
    public Guid? RejectedByUserId { get; private set; }

    private EmploymentContractRejection() { }

    public static EmploymentContractRejection CreatePending(
        int contractId,
        ContractRejectionReason reason,
        string? otherReasonText,
        Guid workflowInstanceId)
    {
        if (contractId <= 0)
            throw new ArgumentOutOfRangeException(nameof(contractId));
        ArgumentNullException.ThrowIfNull(reason);
        if (reason.Id <= 0 || !reason.IsActive)
            throw new InvalidOperationException("The selected rejection reason must be active.");
        if (workflowInstanceId == Guid.Empty)
            throw new ArgumentException("WorkflowInstanceId is required.", nameof(workflowInstanceId));

        var normalizedOtherText = string.IsNullOrWhiteSpace(otherReasonText) ? null : otherReasonText.Trim();
        if (reason.IsOther && normalizedOtherText is null)
            throw new ArgumentException("OtherReasonText is required when the Other reason is selected.", nameof(otherReasonText));
        if (!reason.IsOther && normalizedOtherText is not null)
            throw new ArgumentException("OtherReasonText is only allowed when the Other reason is selected.", nameof(otherReasonText));
        if (normalizedOtherText?.Length > 2000)
            throw new ArgumentOutOfRangeException(nameof(otherReasonText), "OtherReasonText cannot exceed 2000 characters.");

        return new EmploymentContractRejection
        {
            EmploymentContractId = contractId,
            RejectionReasonId = reason.Id,
            RejectionReason = reason,
            OtherReasonText = normalizedOtherText,
            WorkflowInstanceId = workflowInstanceId
        };
    }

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