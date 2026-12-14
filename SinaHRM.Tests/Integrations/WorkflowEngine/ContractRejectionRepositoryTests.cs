using Microsoft.EntityFrameworkCore;
using SinaHRM.Domain.Entities;
using SinaHRM.Domain.Enums;
using SinaHRM.Infrastracture;
using SinaHRM.Infrastracture.Data.Sql.Repositories;
using Xunit;

namespace SinaHRM.Tests.Integrations.WorkflowEngine;

public sealed class ContractRejectionRepositoryTests
{
    [Fact]
    public async Task CreatePendingAsync_ConcurrentSameActionRequestIdAndPayload_ShouldReturnSameId()
    {
        await using var database = await WorkflowInboxTestDatabase.CreateAsync();
        var seed = await SeedAsync(database);
        var actionRequestId = Guid.NewGuid();

        var first = CreatePendingAsync(database, seed, actionRequestId, seed.FirstReasonId);
        var second = CreatePendingAsync(database, seed, actionRequestId, seed.FirstReasonId);

        var results = await Task.WhenAll(first, second);

        Assert.Equal(actionRequestId, results[0]);
        Assert.Equal(actionRequestId, results[1]);
        Assert.Equal(1, await CountRejectionsAsync(database, seed.ContractId));
    }

    [Fact]
    public async Task CreatePendingAsync_ConcurrentDifferentActionRequestIdsAndSamePayload_ShouldReturnCanonicalId()
    {
        await using var database = await WorkflowInboxTestDatabase.CreateAsync();
        var seed = await SeedAsync(database);
        var firstActionRequestId = Guid.NewGuid();
        var secondActionRequestId = Guid.NewGuid();

        var first = CreatePendingAsync(database, seed, firstActionRequestId, seed.FirstReasonId);
        var second = CreatePendingAsync(database, seed, secondActionRequestId, seed.FirstReasonId);

        var results = await Task.WhenAll(first, second);

        Assert.Equal(results[0], results[1]);
        Assert.Contains(results[0], new[] { firstActionRequestId, secondActionRequestId });

        await using var verificationContext = database.CreateDbContext();
        var persisted = await verificationContext.EmploymentContractRejections
            .AsNoTracking()
            .SingleAsync(x => x.EmploymentContractId == seed.ContractId);
        Assert.Equal(results[0], persisted.ActionRequestId);
    }

    [Fact]
    public async Task CreatePendingAsync_ConcurrentSameActionRequestIdAndDifferentPayloads_ShouldRejectTheMismatchedRequest()
    {
        await using var database = await WorkflowInboxTestDatabase.CreateAsync();
        var seed = await SeedAsync(database);
        var actionRequestId = Guid.NewGuid();

        var first = CreatePendingAsync(database, seed, actionRequestId, seed.FirstReasonId);
        var second = CreatePendingAsync(database, seed, actionRequestId, seed.SecondReasonId);

        try
        {
            await Task.WhenAll(first, second);
        }
        catch
        {
            // The request that observes a different durable payload must be rejected.
        }

        Assert.NotEqual(first.IsCompletedSuccessfully, second.IsCompletedSuccessfully);
        var failedTask = first.IsFaulted ? first : second;
        Assert.IsType<InvalidOperationException>(failedTask.Exception!.GetBaseException());

        await using var verificationContext = database.CreateDbContext();
        var persisted = await verificationContext.EmploymentContractRejections
            .AsNoTracking()
            .SingleAsync(x => x.EmploymentContractId == seed.ContractId);
        Assert.Equal(actionRequestId, persisted.ActionRequestId);
        Assert.Contains(persisted.RejectionReasonId, new[] { seed.FirstReasonId, seed.SecondReasonId });
    }

    [Fact]
    public async Task CreatePendingAsync_ConcurrentDifferentPayloads_ShouldAllowOnlyOneAndRejectTheOther()
    {
        await using var database = await WorkflowInboxTestDatabase.CreateAsync();
        var seed = await SeedAsync(database);
        var firstActionRequestId = Guid.NewGuid();
        var secondActionRequestId = Guid.NewGuid();

        var first = CreatePendingAsync(database, seed, firstActionRequestId, seed.FirstReasonId);
        var second = CreatePendingAsync(database, seed, secondActionRequestId, seed.SecondReasonId);

        try
        {
            await Task.WhenAll(first, second);
        }
        catch
        {
            // One request is expected to win; the other must be rejected as a payload mismatch.
        }

        Assert.NotEqual(first.IsCompletedSuccessfully, second.IsCompletedSuccessfully);
        var failedTask = first.IsFaulted ? first : second;
        Assert.IsType<InvalidOperationException>(failedTask.Exception!.GetBaseException());

        await using var verificationContext = database.CreateDbContext();
        var persisted = await verificationContext.EmploymentContractRejections
            .AsNoTracking()
            .SingleAsync(x => x.EmploymentContractId == seed.ContractId);
        Assert.Contains(persisted.ActionRequestId!.Value, new[] { firstActionRequestId, secondActionRequestId });
        Assert.Contains(persisted.RejectionReasonId, new[] { seed.FirstReasonId, seed.SecondReasonId });
        Assert.Equal(1, await verificationContext.EmploymentContractRejections.CountAsync(
            x => x.EmploymentContractId == seed.ContractId));
    }

    private static async Task<Guid> CreatePendingAsync(
        WorkflowInboxTestDatabase database,
        SeedData seed,
        Guid actionRequestId,
        int rejectionReasonId)
    {
        await using var dbContext = database.CreateDbContext();
        var repository = new ContractRejectionRepository(dbContext);

        return await repository.CreatePendingAsync(
            seed.ContractId,
            rejectionReasonId,
            null,
            seed.WorkflowInstanceId,
            seed.WorkflowTaskId,
            seed.RequestedByUserId,
            actionRequestId,
            CancellationToken.None);
    }

    private static async Task<int> CountRejectionsAsync(
        WorkflowInboxTestDatabase database,
        int contractId)
    {
        await using var dbContext = database.CreateDbContext();
        return await dbContext.EmploymentContractRejections.CountAsync(
            x => x.EmploymentContractId == contractId);
    }

    private static async Task<SeedData> SeedAsync(WorkflowInboxTestDatabase database)
    {
        await using var dbContext = database.CreateDbContext();
        var template = await dbContext.EmploymentContractTemplates
            .AsTracking()
            .SingleAsync(x => x.Id == 1);

        var templateVersion = new EmploymentContractTemplateVersion
        {
            VersionNumber = 1,
            TemplateText = "Test employment contract template",
            EmploymentContractTemplateId = template.Id,
            Template = template
        };

        var membership = new Membership { CompanyName = "Test membership" };
        var profession = new Profession { JobName = "Test profession" };
        var jobLocation = new JobLocation
        {
            JobLocationName = "Test location",
            Branch = Branch.headquarter
        };

        var uniqueCode = Guid.NewGuid().ToString("N")[..10];
        var employee = new Employee
        {
            PersonnelCode = uniqueCode,
            FirstName = "Test",
            LastName = "Employee",
            FatherName = "Test Father",
            NationalCode = uniqueCode,
            BirthCertificateNumber = uniqueCode,
            PlaceBirth = "Test City",
            PlaceOfIssuanceOfBirthCertificate = "Test City",
            Gneder = Gender.male,
            EducationalQualification = EducationalQualification.bachelor,
            MaritalStatus = MaritalStatus.single,
            Membership = membership,
            Profession = profession,
            JobLocation = jobLocation
        };

        var workflowInstanceId = Guid.NewGuid();
        var contract = new EmploymentContract
        {
            Employee = employee,
            TemplateVersion = templateVersion,
            ContractNumber = $"TEST-{Guid.NewGuid():N}",
            ContractType = EmploymentContractType.Permanent,
            Status = EmploymentContractStatus.InWorkflow,
            StartDate = DateOnly.FromDateTime(DateTime.UtcNow),
            FinalText = "Test contract text",
            WorkflowInstanceId = workflowInstanceId
        };

        var firstReason = new ContractRejectionReason
        {
            Code = $"TEST_REASON_A_{uniqueCode}",
            Title = "Test reason A",
            IsActive = true,
            IsOther = false,
            DisplayOrder = 1
        };
        var secondReason = new ContractRejectionReason
        {
            Code = $"TEST_REASON_B_{uniqueCode}",
            Title = "Test reason B",
            IsActive = true,
            IsOther = false,
            DisplayOrder = 2
        };

        dbContext.EmploymentContracts.Add(contract);
        dbContext.ContractRejectionReasons.AddRange(firstReason, secondReason);
        await dbContext.SaveChangesAsync();

        return new SeedData(
            contract.Id,
            workflowInstanceId,
            Guid.NewGuid(),
            Guid.NewGuid(),
            firstReason.Id,
            secondReason.Id);
    }

    private sealed record SeedData(
        int ContractId,
        Guid WorkflowInstanceId,
        Guid WorkflowTaskId,
        Guid RequestedByUserId,
        int FirstReasonId,
        int SecondReasonId);
}
