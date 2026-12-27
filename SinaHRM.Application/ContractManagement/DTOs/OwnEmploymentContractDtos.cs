using SinaHRM.Domain.Enums;

namespace SinaHRM.Application.ContractManagement.DTOs;

public sealed record OwnEmploymentContractListItemDto(
    int Id,
    string ContractNumber,
    DateOnly StartDate,
    DateOnly? EndDate,
    EmploymentContractStatus Status);

public sealed record OwnEmploymentContractDetailsDto(
    int Id,
    string ContractNumber,
    DateOnly StartDate,
    DateOnly? EndDate,
    EmploymentContractStatus Status,
    string FinalText,
    DateTimeOffset? SignatureCompletedAtUtc);
