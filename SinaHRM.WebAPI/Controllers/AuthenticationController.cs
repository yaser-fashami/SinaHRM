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

    public AuthenticationController(ILocalAuthenticationService authenticationService)
    {
        _authenticationService = authenticationService;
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
