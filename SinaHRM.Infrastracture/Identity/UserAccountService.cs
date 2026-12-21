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
    private readonly SinaHRMDbContext _dbContext;

    public UserAccountService(
        UserManager<ApplicationUser> userManager,
        SinaHRMDbContext dbContext)
    {
        _userManager = userManager;
        _dbContext = dbContext;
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

    private static UserAccountDto ToDto(ApplicationUser user) =>
        new(
            user.Id,
            user.UserName,
            user.Email,
            user.PhoneNumber,
            user.EmployeeId,
            user.IsEnabled);

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static Result<UserAccountDto> Failure(string code, string message) =>
        Result<UserAccountDto>.Failure(new Error(code, message));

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
