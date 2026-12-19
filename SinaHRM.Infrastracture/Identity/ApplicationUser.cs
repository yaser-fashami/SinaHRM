using Microsoft.AspNetCore.Identity;

namespace SinaHRM.Infrastracture.Identity;

/// <summary>
/// SinaHRM account used for both local authentication and linked external identities.
/// An account may exist without being associated with an employee.
/// </summary>
public sealed class ApplicationUser : IdentityUser<Guid>
{
    public bool IsEnabled { get; set; } = true;

    public int? EmployeeId { get; set; }
}
