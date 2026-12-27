using Microsoft.AspNetCore.Identity;

namespace SinaHRM.Infrastracture.Identity;

/// <summary>
/// SinaHRM account used for both local authentication and linked external identities.
/// An account may exist without being associated with an employee.
/// </summary>
public sealed class ApplicationUser : IdentityUser<Guid>
{
    public bool IsEnabled { get; set; } = true;

    /// <summary>Requires the account to change its password before using protected features.</summary>
    public bool MustChangePassword { get; set; }

    /// <summary>Marks the single account created by the one-time system bootstrap.</summary>
    public bool IsSystemBootstrapAccount { get; set; }

    public int? EmployeeId { get; set; }
}
