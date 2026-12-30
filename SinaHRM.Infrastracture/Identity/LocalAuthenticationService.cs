using Microsoft.AspNetCore.Identity;
using SinaHRM.Application.Identity.Contracts;
using SinaHRM.Application.Identity.Interfaces;
using SinaHRM.Domain.Common;
using SinaHRM.Domain.Exceptions;

namespace SinaHRM.Infrastracture.Identity;

/// <summary>
/// Validates local credentials through ASP.NET Core Identity and issues a SinaHRM JWT.
/// </summary>
public sealed class LocalAuthenticationService : ILocalAuthenticationService
{
    private const string InvalidCredentialsCode = "auth.invalid_credentials";
    private const string InvalidCredentialsMessage = "نام کاربری یا رمز عبور معتبر نیست.";

    private readonly UserManager<ApplicationUser> _userManager;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly LocalJwtTokenService _tokenService;

    public LocalAuthenticationService(
        UserManager<ApplicationUser> userManager,
        SignInManager<ApplicationUser> signInManager,
        LocalJwtTokenService tokenService)
    {
        _userManager = userManager;
        _signInManager = signInManager;
        _tokenService = tokenService;
    }

    public async Task<Result<LocalAuthenticationResponse>> AuthenticateAsync(
        LocalLoginRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(request.UserName) ||
            string.IsNullOrEmpty(request.Password))
        {
            return InvalidCredentials();
        }

        var user = await _userManager.FindByNameAsync(request.UserName.Trim());
        if (user is null || !user.IsEnabled)
        {
            return InvalidCredentials();
        }

        // Enable lockout for accounts provisioned before the lockout policy was introduced.
        if (!await _userManager.GetLockoutEnabledAsync(user))
        {
            var lockoutEnabledResult = await _userManager.SetLockoutEnabledAsync(user, true);
            if (!lockoutEnabledResult.Succeeded)
            {
                return InvalidCredentials();
            }
        }

        var signInResult = await _signInManager.CheckPasswordSignInAsync(
            user,
            request.Password,
            lockoutOnFailure: true);

        if (!signInResult.Succeeded)
        {
            return InvalidCredentials();
        }

        var token = _tokenService.CreateAccessToken(user);

        return Result<LocalAuthenticationResponse>.Success(
            new LocalAuthenticationResponse(
                token.Token,
                token.ExpiresAtUtc,
                user.Id,
                user.UserName ?? request.UserName.Trim(),
                user.MustChangePassword));
    }

    private static Result<LocalAuthenticationResponse> InvalidCredentials() =>
        Result<LocalAuthenticationResponse>.Failure(
            new Error(InvalidCredentialsCode, InvalidCredentialsMessage));
}
