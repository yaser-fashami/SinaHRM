using SinaHRM.Domain.Common;

namespace SinaHRM.Domain.Entities;

public sealed class ContractRejectionReason : BaseEntity<int>
{
    public string Code { get; set; } = null!;
    public string Title { get; set; } = null!;
    public bool IsActive { get; set; }
    public bool IsOther { get; set; }
    public int DisplayOrder { get; set; }

    public ICollection<EmploymentContractRejection> Rejections { get; set; } = new List<EmploymentContractRejection>();
}