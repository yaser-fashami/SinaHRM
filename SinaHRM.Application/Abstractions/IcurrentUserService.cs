namespace SinaHRM.Application.Abstractions;

public interface ICurrentUserService
{
    Guid UserId { get; }

    int? EmployeeId { get; }
}
