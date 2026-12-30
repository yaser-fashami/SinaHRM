using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SinaHRM.WebUI.Models.Identity;
using SinaHRM.WebUI.Services.Interfaces;

namespace SinaHRM.WebUI.Services.Identity;

public sealed class UserProfileApiClient(HttpClient httpClient) : IUserProfileApiClient
{
    public async Task<CurrentUserProfileDto?> GetCurrentProfileAsync(
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync(
            "api/v1.0/auth/profile",
            cancellationToken);

        if (response.StatusCode == HttpStatusCode.Unauthorized ||
            response.StatusCode == HttpStatusCode.Forbidden)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();

        return await response.Content.ReadFromJsonAsync<CurrentUserProfileDto>(
            cancellationToken: cancellationToken);
    }
}
