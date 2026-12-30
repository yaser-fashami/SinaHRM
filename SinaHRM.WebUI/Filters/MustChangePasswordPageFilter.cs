using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace SinaHRM.WebUI.Filters;

/// <summary>
/// Prevents a local session marked for credential replacement from navigating
/// to application pages until the password-change operation succeeds.
/// SSO sessions do not carry this local-only claim.
/// </summary>
public sealed class MustChangePasswordPageFilter : IAsyncPageFilter
{
    public Task OnPageHandlerSelectionAsync(PageHandlerSelectedContext context) =>
        Task.CompletedTask;

    public Task OnPageHandlerExecutionAsync(
        PageHandlerExecutingContext context,
        PageHandlerExecutionDelegate next)
    {
        var httpContext = context.HttpContext;
        var mustChangePassword = string.Equals(
            httpContext.User.FindFirst("sina_must_change_password")?.Value,
            "true",
            StringComparison.OrdinalIgnoreCase);

        if (mustChangePassword)
        {
            var path = httpContext.Request.Path;
            if (!path.Equals("/ChangePassword", StringComparison.OrdinalIgnoreCase) &&
                !path.Equals("/Logout", StringComparison.OrdinalIgnoreCase))
            {
                var returnUrl = $"{path}{httpContext.Request.QueryString}";
                context.Result = new RedirectToPageResult("/ChangePassword", new { returnUrl });
                return Task.CompletedTask;
            }
        }

        return next();
    }
}
