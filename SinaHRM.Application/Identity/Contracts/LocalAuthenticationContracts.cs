namespace SinaHRM.Application.Identity.Contracts;

/// <summary>
/// Credentials submitted to the local SinaHRM authentication endpoint.
/// </summary>
public sealed record LocalLoginRequest(
    string UserName,
    string Password);

/// <summary>
/// Short-lived access token issued by SinaHRM after successful local authentication.
/// </summary>
public sealed record LocalAuthenticationResponse(
    string AccessToken,
    DateTime ExpiresAtUtc,
    Guid UserId,
    string UserName,
    bool MustChangePassword,
    string TokenType = "Bearer");
