using Microsoft.AspNetCore.Http;
using SinaHRM.Application.Abstractions;

namespace SinaHRM.WebAPI.Services;

public sealed class HttpCurrentUserService(
    IHttpContextAccessor httpContextAccessor)
    : ICurrentUserService
{
    public Guid UserId
    {
        get
        {
            var principal = httpContextAccessor.HttpContext?.User;

            if (principal?.Identity?.IsAuthenticated != true)
            {
                throw new InvalidOperationException(
                    "The current HTTP request does not have an authenticated user.");
            }

            var userIdValue = principal.FindFirst("sina_user_id")?.Value;

            if (!Guid.TryParse(userIdValue, out var userId))
            {
                throw new InvalidOperationException(
                    "The authenticated principal does not contain a valid SinaHRM user identifier.");
            }

            return userId;
        }
    }
}
