namespace SinaHRM.WebAPI.Authorization;

public static class SinaRoles
{
    public const string Employee = "Employee";
    public const string HRManager = "HRManager";
    public const string SystemAdmin = "SystemAdmin";

    public static IReadOnlyCollection<string> All { get; } =
        [Employee, HRManager, SystemAdmin];
}
