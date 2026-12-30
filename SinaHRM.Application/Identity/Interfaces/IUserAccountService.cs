using SinaHRM.Application.Identity.Contracts;
using SinaHRM.Domain.Common;

namespace SinaHRM.Application.Identity.Interfaces;

/// <summary>
/// Provisions and manages SinaHRM user accounts independently from
/// the employee/personnel record.
/// </summary>
public interface IUserAccountService
{
    Task<Result<UserAccountDto>> CreateAsync(
        CreateUserAccountRequest request,
        CancellationToken cancellationToken);

    Task<Result<UserAccountDto>> GetByIdAsync(
        Guid userId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Loads the current roles assigned to an enabled internal SinaHRM account.
    /// The returned roles are the sole source for authorization role claims.
    /// </summary>
    Task<Result<IReadOnlyCollection<string>>> GetInternalRolesAsync(
        Guid userId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Loads the authenticated account's display profile from internal Identity and Employee data.
    /// </summary>
    Task<Result<CurrentUserProfileDto>> GetCurrentProfileAsync(
        Guid userId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Finds or provisions the employee account and links the validated Keycloak identity.
    /// Must only be called after cryptographic validation of the external token.
    /// </summary>
    Task<Result<UserAccountDto>> ProvisionFromKeycloakAsync(
        string personnelCode,
        string issuer,
        string subject,
        CancellationToken cancellationToken);

    /// <summary>
    /// Sets the first password for an account that does not have one yet.
    /// This operation must only be invoked by an authorized provisioning process.
    /// </summary>
    Task<Result<UserAccountDto>> SetInitialPasswordAsync(
        Guid userId,
        string password,
        CancellationToken cancellationToken);

    /// <summary>
    /// Changes a local password and username atomically, clearing the mandatory-change flag only on success.
    /// </summary>
    Task<Result<UserAccountDto>> ChangeLocalPasswordAsync(
        Guid userId,
        string currentPassword,
        string newPassword,
        string userName,
        CancellationToken cancellationToken);

    /// <summary>
    /// Links a Keycloak (issuer, subject) identity to an existing local account.
    /// This operation must only be invoked by an authorized provisioning process.
    /// </summary>
    Task<Result<UserAccountDto>> LinkKeycloakIdentityAsync(
        Guid userId,
        string issuer,
        string subject,
        CancellationToken cancellationToken);

    /// <summary>
    /// Links the account to an employee, or removes the link when employeeId is null.
    /// Each employee can be linked to at most one account.
    /// </summary>
    Task<Result<UserAccountDto>> SetEmployeeAsync(
        Guid userId,
        int? employeeId,
        CancellationToken cancellationToken);

    Task<Result<UserAccountDto>> SetEnabledAsync(
        Guid userId,
        bool isEnabled,
        CancellationToken cancellationToken);
}
