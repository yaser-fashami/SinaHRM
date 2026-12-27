using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SinaHRM.Infrastracture;
using SinaHRM.Infrastracture.Identity;

namespace SinaHRM.WebAPI.Authorization;

/// <summary>
/// Seeds the application's roles and performs a one-time, database-coordinated
/// bootstrap of the initial SystemAdmin account.
/// </summary>
public sealed class IdentityRoleSeeder(
    RoleManager<IdentityRole<Guid>> roleManager,
    UserManager<ApplicationUser> userManager,
    SinaHRMDbContext dbContext,
    IConfiguration configuration,
    IHostEnvironment environment)
{
    private const string BootstrapUserName = "admin";
    private const string BootstrapLockResource = "SinaHRM:IdentityRoleSeeder:SystemAdminBootstrap";

    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        try
        {
            // The transaction-owned application lock serializes startup seeding
            // across all application instances sharing this SQL Server database.
            await dbContext.Database.ExecuteSqlInterpolatedAsync(
                $@"DECLARE @lockResult int;
                   EXEC @lockResult = sys.sp_getapplock
                       @Resource = {BootstrapLockResource},
                       @LockMode = 'Exclusive',
                       @LockOwner = 'Transaction',
                       @LockTimeout = 60000;
                   IF @lockResult < 0
                       THROW 51000, 'Could not acquire the SinaHRM identity bootstrap lock.', 1;",
                cancellationToken);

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
                    var errors = string.Join("; ", result.Errors.Select(error => error.Code));
                    throw new InvalidOperationException(
                        $"Could not seed the SinaHRM role '{roleName}'. Identity errors: {errors}");
                }
            }

            // This durable marker prevents password resets and automatic
            // re-promotion on every subsequent application start.
            var alreadyBootstrapped = await userManager.Users
                .AnyAsync(user => user.IsSystemBootstrapAccount, cancellationToken);

            if (alreadyBootstrapped)
            {
                await transaction.CommitAsync(cancellationToken);
                return;
            }

            var initialPassword = configuration["Bootstrap:InitialAdminPassword"];
            if (string.IsNullOrWhiteSpace(initialPassword))
            {
                throw new InvalidOperationException(
                    "Bootstrap:InitialAdminPassword must be supplied through a secure configuration source.");
            }

            var admin = await userManager.FindByNameAsync(BootstrapUserName);
            if (admin is null)
            {
                admin = new ApplicationUser
                {
                    Id = Guid.NewGuid(),
                    UserName = BootstrapUserName,
                    IsEnabled = true,
                    LockoutEnabled = true
                };

                var createResult = await userManager.CreateAsync(admin);
                if (!createResult.Succeeded)
                {
                    var errors = string.Join("; ", createResult.Errors.Select(error => error.Code));
                    throw new InvalidOperationException(
                        $"Could not create the initial '{BootstrapUserName}' account. Identity errors: {errors}");
                }
            }
            else if (!admin.IsEnabled)
            {
                throw new InvalidOperationException(
                    "The configured initial SystemAdmin account exists but is disabled. Enable it through an authorized administrative process before bootstrap.");
            }

            if (!environment.IsDevelopment())
            {
                foreach (var passwordValidator in userManager.PasswordValidators)
                {
                    var validation = await passwordValidator.ValidateAsync(
                        userManager,
                        admin,
                        initialPassword);

                    if (!validation.Succeeded)
                    {
                        var errors = string.Join("; ", validation.Errors.Select(error => error.Code));
                        throw new InvalidOperationException(
                            $"The production Bootstrap:InitialAdminPassword does not satisfy the configured Identity password policy. Errors: {errors}");
                    }
                }
            }

            // Development intentionally uses the approved weak initial password
            // "admin"; the forced-change flag limits its use to bootstrap only.
            // Hashing is still performed by ASP.NET Core Identity.
            admin.PasswordHash = userManager.PasswordHasher.HashPassword(admin, initialPassword);
            var stampResult = await userManager.UpdateSecurityStampAsync(admin);
            if (!stampResult.Succeeded)
            {
                var errors = string.Join("; ", stampResult.Errors.Select(error => error.Code));
                throw new InvalidOperationException(
                    $"Could not rotate the initial SystemAdmin security stamp. Identity errors: {errors}");
            }

            admin.MustChangePassword = true;
            admin.IsSystemBootstrapAccount = true;

            var updateResult = await userManager.UpdateAsync(admin);
            if (!updateResult.Succeeded)
            {
                var errors = string.Join("; ", updateResult.Errors.Select(error => error.Code));
                throw new InvalidOperationException(
                    $"Could not finalize the initial SystemAdmin account. Identity errors: {errors}");
            }

            if (!await userManager.IsInRoleAsync(admin, SinaRoles.SystemAdmin))
            {
                var roleResult = await userManager.AddToRoleAsync(admin, SinaRoles.SystemAdmin);
                if (!roleResult.Succeeded)
                {
                    var errors = string.Join("; ", roleResult.Errors.Select(error => error.Code));
                    throw new InvalidOperationException(
                        $"Could not assign the initial SystemAdmin role. Identity errors: {errors}");
                }
            }

            await transaction.CommitAsync(cancellationToken);
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }
}
