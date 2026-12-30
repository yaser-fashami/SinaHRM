using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SinaHRM.Application.Identity.Contracts;
using SinaHRM.Application.Identity.Interfaces;

namespace SinaHRM.API.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/auth")]
public sealed class AuthenticationController : ControllerBase
{
    private readonly ILocalAuthenticationService _authenticationService;
    private readonly IUserAccountService _userAccountService;

    public AuthenticationController(
        ILocalAuthenticationService authenticationService,
        IUserAccountService userAccountService)
    {
        _authenticationService = authenticationService;
        _userAccountService = userAccountService;
    }

    [Authorize]
    [HttpGet("profile")]
    [ProducesResponseType(typeof(CurrentUserProfileDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<CurrentUserProfileDto>> GetCurrentProfile(
        CancellationToken cancellationToken)
    {
        var userIdValue = User.FindFirst("sina_user_id")?.Value;
        if (!Guid.TryParse(userIdValue, out var userId))
        {
            return Unauthorized();
        }

        var result = await _userAccountService.GetCurrentProfileAsync(
            userId,
            cancellationToken);

        return result.IsSuccess
            ? Ok(result.Value)
            : Forbid();
    }

    [Authorize(AuthenticationSchemes = "LocalJwt")]
    [HttpPost("local/change-password")]
    [ProducesResponseType(typeof(UserAccountDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<UserAccountDto>> ChangeLocalPassword(
        [FromBody] ChangeLocalPasswordRequest request,
        CancellationToken cancellationToken)
    {
        var userIdValue = User.FindFirst("sina_user_id")?.Value;
        if (!Guid.TryParse(userIdValue, out var userId))
        {
            return Unauthorized();
        }

        var result = await _userAccountService.ChangeLocalPasswordAsync(
            userId,
            request.CurrentPassword,
            request.NewPassword,
            request.UserName,
            cancellationToken);

        if (result.IsSuccess)
        {
            return Ok(result.Value);
        }

        return BadRequest(new ProblemDetails
        {
            Title = "Credential change failed",
            Detail = result.Error.Message,
            Status = StatusCodes.Status400BadRequest
        });
    }

    [AllowAnonymous]
    [HttpPost("local/login")]
    [ProducesResponseType(typeof(LocalAuthenticationResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<LocalAuthenticationResponse>> LocalLogin(
        [FromBody] LocalLoginRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _authenticationService.AuthenticateAsync(request, cancellationToken);

        if (result.IsSuccess)
        {
            return Ok(result.Value);
        }

        return Unauthorized(new ProblemDetails
        {
            Title = "Authentication failed",
            Detail = result.Error.Message,
            Status = StatusCodes.Status401Unauthorized
        });
    }
}
