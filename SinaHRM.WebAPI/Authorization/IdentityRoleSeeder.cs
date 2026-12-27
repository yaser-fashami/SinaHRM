using Microsoft.AspNetCore.Identity;

namespace SinaHRM.WebAPI.Authorization;

/// <summary>
/// Ensures the application's known roles exist. It deliberately does not
/// assign privileged roles to any account.
/// </summary>
public sealed class IdentityRoleSeeder(
    RoleManager<IdentityRole<Guid>> roleManager)
{
    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        foreach (var roleName in SinaRoles.All)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (await roleManager.RoleExistsAsync(roleName))
            {
                continue;
            }

            var result = await roleManager.CreateAsync(
                new IdentityRole<Guid>
                {
                    Id = Guid.NewGuid(),
                    Name = roleName
                });

            if (!result.Succeeded &&
                !await roleManager.RoleExistsAsync(roleName))
            {
                var errors = string.Join(
                    "; ",
                    result.Errors.Select(error => error.Code));

                throw new InvalidOperationException(
                    $"Could not seed the SinaHRM role '{roleName}'. Identity errors: {errors}");
            }
        }
    }
}
