using SinaHRM.Application.Identity.Contracts;
using SinaHRM.Domain.Common;

namespace SinaHRM.Application.Identity.Interfaces;

/// <summary>
/// Authenticates a local SinaHRM account and issues a local access token.
/// </summary>
public interface ILocalAuthenticationService
{
    Task<Result<LocalAuthenticationResponse>> AuthenticateAsync(
        LocalLoginRequest request,
        CancellationToken cancellationToken);
}
