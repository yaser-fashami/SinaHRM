using SinaHRM.WebUI.Models.Identity;

namespace SinaHRM.WebUI.Services.Interfaces;

public interface IUserProfileApiClient
{
    Task<CurrentUserProfileDto?> GetCurrentProfileAsync(CancellationToken cancellationToken);
}
