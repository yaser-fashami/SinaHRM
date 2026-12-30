using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SinaHRM.Application.Identity.Contracts;
using SinaHRM.Application.Identity.Interfaces;
using SinaHRM.Domain.Common;
using SinaHRM.Domain.Exceptions;

namespace SinaHRM.Infrastracture.Identity;

/// <summary>
/// ASP.NET Core Identity implementation for account provisioning and maintenance.
/// Authentication and token issuance are deliberately outside this service.
/// </summary>
public sealed class UserAccountService : IUserAccountService
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly RoleManager<IdentityRole<Guid>> _roleManager;
    private readonly SinaHRMDbContext _dbContext;
    private readonly IPersianUserNameGenerator _userNameGenerator;

    public UserAccountService(
        UserManager<ApplicationUser> userManager,
        RoleManager<IdentityRole<Guid>> roleManager,
        SinaHRMDbContext dbContext,
        IPersianUserNameGenerator userNameGenerator)
    {
        _userManager = userManager;
        _roleManager = roleManager;
        _dbContext = dbContext;
        _userNameGenerator = userNameGenerator;
    }

    public async Task<Result<UserAccountDto>> CreateAsync(
        CreateUserAccountRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var userName = request.UserName?.Trim();
        if (string.IsNullOrWhiteSpace(userName))
        {
            return Failure("account.username.required", "نام کاربری الزامی است.");
        }

        var email = NormalizeOptional(request.Email);
        var phoneNumber = NormalizeOptional(request.PhoneNumber);

        if (email is not null && await _userManager.FindByEmailAsync(email) is not null)
        {
            return Failure("account.email.duplicate", "این ایمیل قبلاً برای حساب دیگری ثبت شده است.");
        }

        if (request.EmployeeId is int employeeId)
        {
            var employeeExists = await _dbContext.Emploies
                .AnyAsync(employee => employee.Id == employeeId, cancellationToken);

            if (!employeeExists)
            {
                return Failure("account.employee.not_found", "کارمند انتخاب‌شده وجود ندارد.");
            }

            var employeeAlreadyLinked = await _dbContext.Users
                .AnyAsync(user => user.EmployeeId == employeeId, cancellationToken);

            if (employeeAlreadyLinked)
            {
                return Failure("account.employee.already_linked", "این کارمند به حساب کاربری دیگری متصل است.");
            }
        }

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = userName,
            Email = email,
            PhoneNumber = phoneNumber,
            EmployeeId = request.EmployeeId,
            IsEnabled = true,
            LockoutEnabled = true
        };

        var identityResult = await _userManager.CreateAsync(user);
        if (!identityResult.Succeeded)
        {
            return IdentityFailure(identityResult, "account.create_failed");
        }

        return Result<UserAccountDto>.Success(ToDto(user));
    }

    public async Task<Result<UserAccountDto>> GetByIdAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var user = await _userManager.FindByIdAsync(userId.ToString());
        return user is null
            ? Failure("account.not_found", "حساب کاربری موردنظر پیدا نشد.")
            : Result<UserAccountDto>.Success(ToDto(user));
    }

    public async Task<Result<IReadOnlyCollection<string>>> GetInternalRolesAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return Result<IReadOnlyCollection<string>>.Failure(
                new Error("account.not_found", "حساب کاربری احرازشده دیگر وجود ندارد."));
        }

        if (!user.IsEnabled)
        {
            return Result<IReadOnlyCollection<string>>.Failure(
                new Error("account.disabled", "حساب کاربری غیرفعال است."));
        }

        var roles = await _userManager.GetRolesAsync(user);
        cancellationToken.ThrowIfCancellationRequested();

        IReadOnlyCollection<string> internalRoles = roles
            .Where(role => !string.IsNullOrWhiteSpace(role))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(role => role, StringComparer.Ordinal)
            .ToArray();

        return Result<IReadOnlyCollection<string>>.Success(internalRoles);
    }

    public async Task<Result<CurrentUserProfileDto>> GetCurrentProfileAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is null || !user.IsEnabled)
        {
            return Result<CurrentUserProfileDto>.Failure(
                new Error("account.profile.unavailable", "پروفایل حساب کاربری در دسترس نیست."));
        }

        var roles = await _userManager.GetRolesAsync(user);
        cancellationToken.ThrowIfCancellationRequested();

        string? personnelCode = null;
        if (user.EmployeeId is int employeeId)
        {
            personnelCode = await _dbContext.Emploies
                .AsNoTracking()
                .Where(employee => employee.Id == employeeId)
                .Select(employee => employee.PersonnelCode)
                .SingleOrDefaultAsync(cancellationToken);
        }

        IReadOnlyCollection<string> internalRoles = roles
            .Where(role => !string.IsNullOrWhiteSpace(role))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(role => role, StringComparer.Ordinal)
            .ToArray();

        return Result<CurrentUserProfileDto>.Success(
            new CurrentUserProfileDto(user.UserName, internalRoles, personnelCode));
    }

    public async Task<Result<UserAccountDto>> SetInitialPasswordAsync(
        Guid userId,
        string password,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrEmpty(password))
        {
            return Failure("account.password.required", "رمز عبور الزامی است.");
        }

        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return Failure("account.not_found", "حساب کاربری موردنظر پیدا نشد.");
        }

        if (await _userManager.HasPasswordAsync(user))
        {
            return Failure("account.password.already_set", "برای این حساب قبلاً رمز عبور تعیین شده است.");
        }

        var identityResult = await _userManager.AddPasswordAsync(user, password);
        return identityResult.Succeeded
            ? Result<UserAccountDto>.Success(ToDto(user))
            : IdentityFailure(identityResult, "account.password.invalid");
    }

    public async Task<Result<UserAccountDto>> ChangeLocalPasswordAsync(
        Guid userId,
        string currentPassword,
        string newPassword,
        string userName,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var normalizedUserName = userName?.Trim();
        if (string.IsNullOrWhiteSpace(currentPassword) ||
            string.IsNullOrWhiteSpace(newPassword) ||
            string.IsNullOrWhiteSpace(normalizedUserName))
        {
            return Failure("account.credentials.required", "رمز عبور فعلی، رمز عبور جدید و نام کاربری الزامی هستند.");
        }

        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return Failure("account.not_found", "حساب کاربری موردنظر پیدا نشد.");
        }

        if (!user.IsEnabled)
        {
            return Failure("account.disabled", "حساب کاربری غیرفعال است.");
        }

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);

        var passwordResult = await _userManager.ChangePasswordAsync(
            user,
            currentPassword,
            newPassword);

        if (!passwordResult.Succeeded)
        {
            await transaction.RollbackAsync(cancellationToken);
            return PasswordPolicyFailure(passwordResult);
        }

        var userNameResult = await _userManager.SetUserNameAsync(user, normalizedUserName);
        if (!userNameResult.Succeeded)
        {
            await transaction.RollbackAsync(cancellationToken);
            return IdentityFailure(userNameResult, "account.username.change_failed");
        }

        user.MustChangePassword = false;
        var updateResult = await _userManager.UpdateAsync(user);
        if (!updateResult.Succeeded)
        {
            await transaction.RollbackAsync(cancellationToken);
            return IdentityFailure(updateResult, "account.credentials.update_failed");
        }

        await transaction.CommitAsync(cancellationToken);
        return Result<UserAccountDto>.Success(ToDto(user));
    }

    public async Task<Result<UserAccountDto>> LinkKeycloakIdentityAsync(
        Guid userId,
        string issuer,
        string subject,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!Uri.TryCreate(issuer, UriKind.Absolute, out _))
        {
            return Failure("account.external_identity.issuer_invalid", "نشانی صادرکننده هویت معتبر نیست.");
        }

        if (string.IsNullOrWhiteSpace(subject))
        {
            return Failure("account.external_identity.subject_required", "شناسه هویت خارجی الزامی است.");
        }

        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return Failure("account.not_found", "حساب کاربری موردنظر پیدا نشد.");
        }

        var existingLink = await _userManager.FindByLoginAsync(issuer, subject);
        if (existingLink is not null)
        {
            return existingLink.Id == userId
                ? Result<UserAccountDto>.Success(ToDto(user))
                : Failure("account.external_identity.already_linked", "این هویت خارجی به حساب دیگری متصل است.");
        }

        var identityResult = await _userManager.AddLoginAsync(
            user,
            new UserLoginInfo(issuer, subject, "Keycloak"));

        return identityResult.Succeeded
            ? Result<UserAccountDto>.Success(ToDto(user))
            : IdentityFailure(identityResult, "account.external_identity.link_failed");
    }

    public async Task<Result<UserAccountDto>> SetEmployeeAsync(
        Guid userId,
        int? employeeId,
        CancellationToken cancellationToken)
    {
        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return Failure("account.not_found", "حساب کاربری موردنظر پیدا نشد.");
        }

        if (employeeId is int requestedEmployeeId)
        {
            var employeeExists = await _dbContext.Emploies
                .AnyAsync(employee => employee.Id == requestedEmployeeId, cancellationToken);

            if (!employeeExists)
            {
                return Failure("account.employee.not_found", "کارمند انتخاب‌شده وجود ندارد.");
            }

            var employeeAlreadyLinked = await _dbContext.Users
                .AnyAsync(
                    existingUser => existingUser.EmployeeId == requestedEmployeeId &&
                                    existingUser.Id != userId,
                    cancellationToken);

            if (employeeAlreadyLinked)
            {
                return Failure("account.employee.already_linked", "این کارمند به حساب کاربری دیگری متصل است.");
            }
        }

        if (user.EmployeeId == employeeId)
        {
            return Result<UserAccountDto>.Success(ToDto(user));
        }

        user.EmployeeId = employeeId;
        var identityResult = await _userManager.UpdateAsync(user);

        return identityResult.Succeeded
            ? Result<UserAccountDto>.Success(ToDto(user))
            : IdentityFailure(identityResult, "account.update_failed");
    }

    public async Task<Result<UserAccountDto>> SetEnabledAsync(
        Guid userId,
        bool isEnabled,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return Failure("account.not_found", "حساب کاربری موردنظر پیدا نشد.");
        }

        if (user.IsEnabled == isEnabled)
        {
            return Result<UserAccountDto>.Success(ToDto(user));
        }

        user.IsEnabled = isEnabled;
        var identityResult = await _userManager.UpdateAsync(user);

        return identityResult.Succeeded
            ? Result<UserAccountDto>.Success(ToDto(user))
            : IdentityFailure(identityResult, "account.update_failed");
    }

    public async Task<Result<UserAccountDto>> ProvisionFromKeycloakAsync(
        string personnelCode,
        string issuer,
        string subject,
        CancellationToken cancellationToken)
    {
        personnelCode = personnelCode?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(personnelCode))
        {
            return Failure("account.personnel_code.required", "کد پرسنلی در هویت سازمانی موجود نیست.");
        }

        if (!Uri.TryCreate(issuer, UriKind.Absolute, out _) ||
            string.IsNullOrWhiteSpace(subject))
        {
            return Failure("account.external_identity.invalid", "هویت خارجی معتبر نیست.");
        }

        var employee = await _dbContext.Emploies
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.PersonnelCode == personnelCode,
                cancellationToken);

        if (employee is null)
        {
            return Failure("account.employee.not_found", "کارمند متناظر با کد پرسنلی پیدا نشد.");
        }

        var nationalCode = employee.NationalCode?.Trim();
        if (string.IsNullOrWhiteSpace(nationalCode))
        {
            return Failure("account.employee.national_code_missing", "کد ملی کارمند برای ایجاد رمز اولیه ثبت نشده است.");
        }

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);

        try
        {
            var linkedUser = await _userManager.FindByLoginAsync(issuer, subject);
            var employeeUser = await _userManager.Users
                .SingleOrDefaultAsync(user => user.EmployeeId == employee.Id, cancellationToken);

            if (linkedUser is not null && linkedUser.EmployeeId != employee.Id)
            {
                return Failure(
                    "account.external_identity.conflict",
                    "هویت سازمانی قبلاً به حساب دیگری متصل شده است.");
            }

            if (employeeUser is not null &&
                linkedUser is not null &&
                employeeUser.Id != linkedUser.Id)
            {
                return Failure(
                    "account.employee.identity_conflict",
                    "حساب کارمند با اتصال هویت سازمانی سازگار نیست.");
            }

            var user = employeeUser ?? linkedUser;
            if (user is not null && !user.IsEnabled)
            {
                return Failure("account.disabled", "حساب کاربری غیرفعال است.");
            }

            if (user is not null)
            {
                var existingLogins = await _userManager.GetLoginsAsync(user);
                var conflictingLogin = existingLogins.Any(login =>
                    !string.Equals(login.LoginProvider, issuer, StringComparison.Ordinal) ||
                    !string.Equals(login.ProviderKey, subject, StringComparison.Ordinal));

                if (conflictingLogin)
                {
                    return Failure(
                        "account.employee.external_identity_conflict",
                        "این حساب کاربری قبلاً به هویت سازمانی دیگری متصل شده است.");
                }
            }

            if (user is null)
            {
                var userName = await GenerateEmployeeUserNameAsync(
                    employee.FirstName,
                    employee.LastName,
                    personnelCode,
                    employee.Id,
                    cancellationToken);

                if (userName is null)
                {
                    return Failure(
                        "account.username.cannot_generate",
                        "برای کارمند نام کاربری یکتا قابل تولید نیست.");
                }

                user = new ApplicationUser
                {
                    Id = Guid.NewGuid(),
                    UserName = userName,
                    Email = string.IsNullOrWhiteSpace(employee.Email) ? null : employee.Email.Trim(),
                    PhoneNumber = string.IsNullOrWhiteSpace(employee.MobileNumber) ? null : employee.MobileNumber.Trim(),
                    EmployeeId = employee.Id,
                    IsEnabled = true,
                    LockoutEnabled = true,
                    MustChangePassword = true
                };

                var createResult = await _userManager.CreateAsync(user);
                if (!createResult.Succeeded)
                {
                    return IdentityFailure(createResult, "account.provision.create_failed");
                }
            }

            if (!await _userManager.HasPasswordAsync(user))
            {
                var passwordResult = await _userManager.AddPasswordAsync(user, nationalCode);
                if (!passwordResult.Succeeded)
                {
                    return IdentityFailure(passwordResult, "account.provision.initial_password_failed");
                }
            }

            if (!await _roleManager.RoleExistsAsync("Employee"))
            {
                var roleResult = await _roleManager.CreateAsync(
                    new IdentityRole<Guid>
                    {
                        Id = Guid.NewGuid(),
                        Name = "Employee"
                    });

                if (!roleResult.Succeeded && !await _roleManager.RoleExistsAsync("Employee"))
                {
                    return IdentityFailure(roleResult, "account.provision.role_create_failed");
                }
            }

            if (!await _userManager.IsInRoleAsync(user, "Employee"))
            {
                var roleAssignment = await _userManager.AddToRoleAsync(user, "Employee");
                if (!roleAssignment.Succeeded)
                {
                    return IdentityFailure(roleAssignment, "account.provision.role_assignment_failed");
                }
            }

            if (linkedUser is null)
            {
                var linkResult = await _userManager.AddLoginAsync(
                    user,
                    new UserLoginInfo(issuer, subject, "Keycloak"));

                if (!linkResult.Succeeded)
                {
                    return IdentityFailure(linkResult, "account.provision.identity_link_failed");
                }
            }

            await transaction.CommitAsync(cancellationToken);
            return Result<UserAccountDto>.Success(ToDto(user));
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync(cancellationToken);

            // A concurrent first login may have won the unique EmployeeId race.
            // Re-read the committed account and accept it only when the external
            // identity link points to that exact account.
            var winner = await _userManager.Users
                .SingleOrDefaultAsync(user => user.EmployeeId == employee.Id, cancellationToken);
            var winnerLink = await _userManager.FindByLoginAsync(issuer, subject);

            if (winner is not null &&
                winner.IsEnabled &&
                winnerLink is not null &&
                winnerLink.Id == winner.Id)
            {
                return Result<UserAccountDto>.Success(ToDto(winner));
            }

            return Failure(
                "account.provision.concurrent_conflict",
                "ایجاد حساب کارمند هم‌زمان با درخواست دیگری انجام شده است؛ ورود را دوباره تکرار کنید.");
        }
    }

    private async Task<string?> GenerateEmployeeUserNameAsync(
        string? firstName,
        string? lastName,
        string personnelCode,
        int employeeId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var personnelPart = new string((personnelCode ?? string.Empty)
            .Where(char.IsAsciiLetterOrDigit)
            .ToArray())
            .ToLowerInvariant();

        var baseName = _userNameGenerator.Generate(firstName, lastName)
            ?? $"employee.{(personnelPart.Length > 0 ? personnelPart : employeeId.ToString())}";

        if (await _userManager.FindByNameAsync(baseName) is null)
        {
            return baseName;
        }

        var personnelSuffix = personnelPart.Length > 0
            ? personnelPart
            : employeeId.ToString();

        var suffixedName = $"{baseName}.{personnelSuffix}";
        if (await _userManager.FindByNameAsync(suffixedName) is null)
        {
            return suffixedName;
        }

        var employeeFallback = $"employee.{employeeId}";
        return await _userManager.FindByNameAsync(employeeFallback) is null
            ? employeeFallback
            : null;
    }

    private static UserAccountDto ToDto(ApplicationUser user) =>
        new(
            user.Id,
            user.UserName,
            user.Email,
            user.PhoneNumber,
            user.EmployeeId,
            user.IsEnabled,
            user.MustChangePassword);

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static Result<UserAccountDto> Failure(string code, string message) =>
        Result<UserAccountDto>.Failure(new Error(code, message));

    private Result<UserAccountDto> PasswordPolicyFailure(IdentityResult identityResult)
    {
        var passwordOptions = _userManager.Options.Password;

        var messages = identityResult.Errors
            .Select(error => error.Code switch
            {
                "PasswordTooShort" =>
                    $"رمز عبور باید حداقل {passwordOptions.RequiredLength} نویسه داشته باشد.",
                "PasswordRequiresNonAlphanumeric" =>
                    "رمز عبور باید حداقل شامل یک نویسه غیرحرفی‌عددی (مانند @، # یا !) باشد.",
                "PasswordRequiresDigit" =>
                    "رمز عبور باید حداقل شامل یک رقم باشد.",
                "PasswordRequiresLower" =>
                    "رمز عبور باید حداقل شامل یک حرف کوچک انگلیسی باشد.",
                "PasswordRequiresUpper" =>
                    "رمز عبور باید حداقل شامل یک حرف بزرگ انگلیسی باشد.",
                "PasswordRequiresUniqueChars" =>
                    $"رمز عبور باید حداقل شامل {passwordOptions.RequiredUniqueChars} نویسه متفاوت باشد.",
                "PasswordMismatch" =>
                    "رمز عبور فعلی واردشده صحیح نیست.",
                _ =>
                    "رمز عبور یا اطلاعات ورود با الزامات امنیتی سامانه مطابقت ندارد."
            })
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        return Failure(
            "account.password.change_failed",
            messages.Length == 0
                ? "تغییر رمز عبور انجام نشد. اطلاعات واردشده را بررسی کنید."
                : string.Join(Environment.NewLine, messages));
    }

    private static Result<UserAccountDto> IdentityFailure(
        IdentityResult identityResult,
        string code)
    {
        var message = string.Join(
            " ",
            identityResult.Errors.Select(error => error.Description));

        return Failure(code, string.IsNullOrWhiteSpace(message)
            ? "عملیات مدیریت حساب کاربری انجام نشد."
            : message);
    }
}


/// <summary>
/// Allows the employee's NationalCode only as the first password for an
/// employee-linked account. All other password changes use the standard
/// ASP.NET Core Identity password policy.
/// </summary>
public sealed class NationalCodeInitialPasswordValidator : IPasswordValidator<ApplicationUser>
{
    private readonly SinaHRMDbContext _dbContext;

    public NationalCodeInitialPasswordValidator(SinaHRMDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<IdentityResult> ValidateAsync(
        UserManager<ApplicationUser> manager,
        ApplicationUser user,
        string? password)
    {
        if (user.PasswordHash is null &&
            user.EmployeeId.HasValue &&
            !string.IsNullOrWhiteSpace(password))
        {
            var nationalCode = await _dbContext.Emploies
                .AsNoTracking()
                .Where(employee => employee.Id == user.EmployeeId.Value)
                .Select(employee => employee.NationalCode)
                .SingleOrDefaultAsync();

            if (!string.IsNullOrWhiteSpace(nationalCode) &&
                string.Equals(nationalCode.Trim(), password, StringComparison.Ordinal))
            {
                return IdentityResult.Success;
            }
        }

        return await new PasswordValidator<ApplicationUser>()
            .ValidateAsync(manager, user, password);
    }
}
