namespace SinaHRM.WebUI.Models.Identity;

public sealed record CurrentUserProfileDto(
    string? UserName,
    IReadOnlyCollection<string> Roles,
    string? PersonnelCode);
