using Microsoft.AspNetCore.Mvc;
using SinaHRM.WebUI.Models.Identity;
using SinaHRM.WebUI.Services.Interfaces;

namespace SinaHRM.WebUI.ViewComponents;

public sealed class UserProfileViewComponent(
    IUserProfileApiClient profileApiClient,
    ILogger<UserProfileViewComponent> logger) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
    {
        CurrentUserProfileDto? profile = null;

        try
        {
            profile = await profileApiClient.GetCurrentProfileAsync(
                HttpContext.RequestAborted);
        }
        catch (HttpRequestException exception)
        {
            logger.LogWarning(exception, "Could not load the current user's profile.");
        }
        catch (System.Text.Json.JsonException exception)
        {
            logger.LogWarning(exception, "The current user profile response was invalid.");
        }

        var roleLabels = profile?.Roles
            .Select(GetRoleLabel)
            .Where(label => !string.IsNullOrWhiteSpace(label))
            .Distinct(StringComparer.Ordinal)
            .ToArray() ?? [];

        var model = new UserProfileViewModel(
            profile?.UserName ?? User.Identity?.Name ?? "کاربر",
            roleLabels,
            profile?.PersonnelCode);

        return View(model);
    }

    private static string GetRoleLabel(string role) => role switch
    {
        "SystemAdmin" => "مدیر سامانه",
        "HRManager" => "مدیر منابع انسانی",
        "Employee" => "کارمند",
        _ => role
    };
}

public sealed record UserProfileViewModel(
    string UserName,
    IReadOnlyCollection<string> RoleLabels,
    string? PersonnelCode);
