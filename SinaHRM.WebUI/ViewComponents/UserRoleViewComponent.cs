using Microsoft.AspNetCore.Mvc;
using SinaHRM.WebUI.Services.Interfaces;

namespace SinaHRM.WebUI.ViewComponents;

public sealed class UserRoleViewComponent(
    IUserProfileApiClient profileApiClient,
    ILogger<UserRoleViewComponent> logger) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
    {
        IReadOnlyCollection<string> roleLabels = [];

        try
        {
            var profile = await profileApiClient.GetCurrentProfileAsync(
                HttpContext.RequestAborted);

            roleLabels = profile?.Roles
                .Select(GetRoleLabel)
                .Where(label => !string.IsNullOrWhiteSpace(label))
                .Distinct(StringComparer.Ordinal)
                .ToArray() ?? [];
        }
        catch (HttpRequestException exception)
        {
            logger.LogWarning(exception, "Could not load the current user's roles for the toolbar.");
        }
        catch (System.Text.Json.JsonException exception)
        {
            logger.LogWarning(exception, "The current user's role response was invalid.");
        }

        return View(roleLabels);
    }

    private static string GetRoleLabel(string role) => role switch
    {
        "SystemAdmin" => "مدیر سامانه",
        "HRManager" => "مدیر منابع انسانی",
        "Employee" => "کارمند",
        _ => role
    };
}
