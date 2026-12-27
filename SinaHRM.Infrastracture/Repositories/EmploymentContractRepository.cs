using Microsoft.EntityFrameworkCore;
using SinaHRM.Application.ContractManagement.Interfaces;
using SinaHRM.Application.Integrations.WorkflowEngine.Contracts;
using SinaHRM.Domain.Common;
using SinaHRM.Domain.Entities;
using SinaHRM.Domain.Enums;
using SinaHRM.Domain.Exceptions;
using SinaHRM.Infrastracture;

public sealed class EmploymentContractRepository : IEmploymentContractRepository
{
    private readonly SinaHRMDbContext _context;
    private readonly IPersianDatePeriodService _periodService;

    public EmploymentContractRepository(SinaHRMDbContext context, IPersianDatePeriodService periodService)
    {
        _context = context;
        _periodService = periodService;
    }

    public async Task<string> GetContractNumberAsync(bool isTehran, DateOnly contractDate, CancellationToken cancellationToken = default)
    {
        var period = _periodService.GetPeriod(contractDate.ToDateTime(new TimeOnly(0, 0)));
        var periodCode = period.PeriodCode;

        var lastSequence = await _context.EmploymentContracts
            .Where(x =>
                x.ContractNumber != null &&
                x.ContractNumber.Length == 13 &&
                x.ContractNumber.Substring(2, 5) == periodCode)
            .Select(x => x.ContractNumber!.Substring(8, 5))
            .OrderByDescending(x => x)
            .FirstOrDefaultAsync(cancellationToken);

        var sequence = lastSequence is null
            ? 1
            : int.Parse(lastSequence);

        if (lastSequence is not null)
        {
            sequence++;
        }

        if (sequence > 99999)
        {
            throw new InvalidOperationException(
                "ظرفیت شماره‌گذاری قراردادها در این دوره تکمیل شده است.");
        }

        var prefix = isTehran ? "TH" : "BN";
        return $"{prefix}{periodCode}-{sequence:D5}";
    }

    public async Task<DateOnly?> GetLatestValidContractEndDateAsync(
        int employeeId,
        CancellationToken cancellationToken = default)
    {
        return await _context.EmploymentContracts
            .AsNoTracking()
            .Where(x =>
                x.EmployeeId == employeeId &&
                (x.Status == EmploymentContractStatus.Active ||
                 x.Status == EmploymentContractStatus.Expired) && x.EndDate != null)
            .OrderByDescending(x => x.EndDate)
            .Select(x => x.EndDate)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<EmploymentContract?> GetForWorkflowStartAsync(
        int contractId,
        CancellationToken cancellationToken)
    {
        return await _context.EmploymentContracts
            .AsNoTracking()
            .SingleOrDefaultAsync(
                x => x.Id == contractId && !x.IsDelete,
                cancellationToken);
    }

    public async Task<IReadOnlyList<EmploymentContract>> GetForEmployeeAsync(
        int employeeId,
        CancellationToken cancellationToken)
    {
        return await _context.EmploymentContracts
            .AsNoTracking()
            .Where(contract => !contract.IsDelete && contract.EmployeeId == employeeId)
            .OrderByDescending(contract => contract.StartDate)
            .ToListAsync(cancellationToken);
    }

    public async Task<EmploymentContract?> GetForEmployeeAsync(
        int contractId,
        int employeeId,
        CancellationToken cancellationToken)
    {
        return await _context.EmploymentContracts
            .AsNoTracking()
            .SingleOrDefaultAsync(
                contract => !contract.IsDelete &&
                            contract.Id == contractId &&
                            contract.EmployeeId == employeeId,
                cancellationToken);
    }

    public async Task<ContractWorkflowReference?> GetWorkflowReferenceAsync(
        int contractId,
        CancellationToken cancellationToken)
    {
        return await _context.EmploymentContracts
            .AsNoTracking()
            .Where(x => x.Id == contractId && !x.IsDelete)
            .Select(x => new ContractWorkflowReference(x.Id, x.WorkflowInstanceId))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<bool> TrySetWorkflowInstanceIdAsync(
        int contractId,
        Guid workflowInstanceId,
        CancellationToken cancellationToken)
    {
        if (workflowInstanceId == Guid.Empty)
            throw new ArgumentException("WorkflowInstanceId is required.", nameof(workflowInstanceId));

        var affected = await _context.EmploymentContracts
            .Where(x =>
                x.Id == contractId &&
                !x.IsDelete &&
                x.Status == EmploymentContractStatus.Draft &&
                (x.WorkflowInstanceId == null || x.WorkflowInstanceId == workflowInstanceId))
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(x => x.WorkflowInstanceId, (Guid?)workflowInstanceId)
                    .SetProperty(x => x.Status, EmploymentContractStatus.InWorkflow),
                cancellationToken);

        return affected == 1;
    }

    public async Task<Result<EmploymentContract>> SaveContractWithGeneratedContractNumberAsync(
        EmploymentContract contract,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var hasInProcessContract = await _context.EmploymentContracts
                .AnyAsync(x =>
                    x.EmployeeId == contract.EmployeeId &&
                    (x.Status == EmploymentContractStatus.Draft ||
                     x.Status == EmploymentContractStatus.InWorkflow ||
                     x.Status == EmploymentContractStatus.PendingSignature ||
                     x.Status == EmploymentContractStatus.Signed ||
                     x.Status == EmploymentContractStatus.Rejected),
                    cancellationToken);

            if (hasInProcessContract)
            {
                return Result<EmploymentContract>.Failure(
                    new InProcessContractExistError(
                        contract.ContractNumber.Substring(2, 5),
                        contract.DisplayEmployee?.FullName));
            }

            await _context.EmploymentContracts.AddAsync(contract, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);

            return Result<EmploymentContract>.Success(
                contract,
                $" قرارداد به شماره {contract.ContractNumber} برای {contract.DisplayEmployee?.FullName} در وضعیت پیش نویس ثبت شد");
        }
        catch (Exception ex)
        {
            return Result<EmploymentContract>.Failure(new ExceptionError(ex));
        }
    }
}
