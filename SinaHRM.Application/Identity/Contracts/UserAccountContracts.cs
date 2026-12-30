namespace SinaHRM.Application.Identity.Contracts;

/// <summary>
/// Input for provisioning an account. Password setup is intentionally handled
/// by the separate local-authentication flow.
/// </summary>
public sealed record CreateUserAccountRequest(
    string UserName,
    string? Email = null,
    string? PhoneNumber = null,
    int? EmployeeId = null);

/// <summary>
/// Account data safe to return to account-management callers.
/// Never includes password hashes or authentication tokens.
/// </summary>
public sealed record UserAccountDto(
    Guid Id,
    string? UserName,
    string? Email,
    string? PhoneNumber,
    int? EmployeeId,
    bool IsEnabled,
    bool MustChangePassword);

/// <summary>
/// Profile data for the currently authenticated SinaHRM account.
/// Role values always originate from the internal SinaHRM Identity store.
/// </summary>
public sealed record CurrentUserProfileDto(
    string? UserName,
    IReadOnlyCollection<string> Roles,
    string? PersonnelCode);

/// <summary>
/// Changes the authenticated local user's password and username as one operation.
/// </summary>
public sealed record ChangeLocalPasswordRequest(
    string CurrentPassword,
    string NewPassword,
    string UserName);


/// <summary>
/// Result of resolving an employee's first or subsequent Keycloak sign-in.
/// </summary>
public sealed record KeycloakEmployeeAccountRequest(
    string PersonnelCode,
    string Issuer,
    string Subject);
