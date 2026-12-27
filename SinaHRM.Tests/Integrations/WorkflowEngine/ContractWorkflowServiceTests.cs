using SinaHRM.Application.Abstractions.Persistence;
using SinaHRM.Application.ContractManagement.Interfaces;
using SinaHRM.Application.Integrations.WorkflowEngine.Contracts;
using SinaHRM.Application.Integrations.WorkflowEngine.Interfaces;
using SinaHRM.Application.Integrations.WorkflowEngine.Services;
using SinaHRM.Domain.Common;
using SinaHRM.Domain.Entities;
using SinaHRM.Domain.Enums;
using Xunit;

namespace SinaHRM.Tests.Integrations.WorkflowEngine;

public sealed class ContractWorkflowServiceTests
{
    [Fact]
    public async Task StartForDraftContractAsync_DraftWithoutWorkflow_ShouldStartAndPersistWorkflow()
    {
        var contract = CreateContract(42);
        var repository = new FakeEmploymentContractRepository(contract);
        var workflowInstanceId = Guid.NewGuid();
        var gateway = new FakeWorkflowEngineGateway((_, _) => Task.FromResult(workflowInstanceId));
        var service = new ContractWorkflowService(repository, gateway);

        var result = await service.StartForDraftContractAsync(contract.Id, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(workflowInstanceId, result.Value);
        Assert.Equal(workflowInstanceId, contract.WorkflowInstanceId);
        Assert.Equal(1, gateway.Calls.Count);

        var request = Assert.Single(gateway.Calls);
        Assert.Equal("CONTRACT_APPROVAL", request.WorkflowDefinitionCode);
        Assert.Equal("EmploymentContract", request.BusinessType);
        Assert.Equal("42", request.BusinessReference);
        Assert.Equal("employment-contract:42:workflow-start:v1", request.IdempotencyKey);
        Assert.Equal("employment-contract:42:workflow-start-correlation:v1", request.CorrelationId);
        Assert.Equal(1, request.ContractSchemaVersion);
        Assert.Null(request.Input);
    }

    [Fact]
    public async Task StartForDraftContractAsync_NonDraftContract_ShouldReturnConflictWithoutCallingGateway()
    {
        var contract = CreateContract(42, EmploymentContractStatus.PendingSignature);
        var repository = new FakeEmploymentContractRepository(contract);
        var gateway = new FakeWorkflowEngineGateway();
        var service = new ContractWorkflowService(repository, gateway);

        var result = await service.StartForDraftContractAsync(contract.Id, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("409", result.Error.Code);
        Assert.Empty(gateway.Calls);
        Assert.Equal(0, repository.PersistCalls);
    }

    [Fact]
    public async Task StartForDraftContractAsync_ExistingWorkflowInstance_ShouldReturnExistingIdWithoutCallingGateway()
    {
        var existingWorkflowInstanceId = Guid.NewGuid();
        var contract = CreateContract(42);
        contract.WorkflowInstanceId = existingWorkflowInstanceId;
        var repository = new FakeEmploymentContractRepository(contract);
        var gateway = new FakeWorkflowEngineGateway();
        var service = new ContractWorkflowService(repository, gateway);

        var result = await service.StartForDraftContractAsync(contract.Id, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(existingWorkflowInstanceId, result.Value);
        Assert.Empty(gateway.Calls);
        Assert.Equal(0, repository.PersistCalls);
    }

    [Fact]
    public async Task StartForDraftContractAsync_ContractNotFound_ShouldReturnNotFoundWithoutCallingGateway()
    {
        var repository = new FakeEmploymentContractRepository(null);
        var gateway = new FakeWorkflowEngineGateway();
        var service = new ContractWorkflowService(repository, gateway);

        var result = await service.StartForDraftContractAsync(42, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("404", result.Error.Code);
        Assert.Empty(gateway.Calls);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task StartForDraftContractAsync_InvalidContractId_ShouldReturnBadRequest(int contractId)
    {
        var repository = new FakeEmploymentContractRepository(null);
        var gateway = new FakeWorkflowEngineGateway();
        var service = new ContractWorkflowService(repository, gateway);

        var result = await service.StartForDraftContractAsync(contractId, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("400", result.Error.Code);
        Assert.Equal(0, repository.ReadCalls);
        Assert.Empty(gateway.Calls);
    }

    [Fact]
    public async Task StartForDraftContractAsync_GatewayThrows_ShouldNotPersistWorkflowInstanceId()
    {
        var contract = CreateContract(42);
        var repository = new FakeEmploymentContractRepository(contract);
        var gateway = new FakeWorkflowEngineGateway((_, _) =>
            Task.FromException<Guid>(new HttpRequestException("WorkflowEngine unavailable")));
        var service = new ContractWorkflowService(repository, gateway);

        await Assert.ThrowsAsync<HttpRequestException>(
            () => service.StartForDraftContractAsync(contract.Id, CancellationToken.None));

        Assert.Null(contract.WorkflowInstanceId);
        Assert.Equal(0, repository.PersistCalls);
    }

    [Fact]
    public async Task StartForDraftContractAsync_PersistenceRaceWithSameWorkflowId_ShouldReturnSuccess()
    {
        var workflowInstanceId = Guid.NewGuid();
        var contract = CreateContract(42);
        var repository = new FakeEmploymentContractRepository(contract)
        {
            PersistResult = false,
            OnPersistAttempt = () => contract.WorkflowInstanceId = workflowInstanceId
        };
        var gateway = new FakeWorkflowEngineGateway((_, _) => Task.FromResult(workflowInstanceId));
        var service = new ContractWorkflowService(repository, gateway);

        var result = await service.StartForDraftContractAsync(contract.Id, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(workflowInstanceId, result.Value);
        Assert.Equal(1, gateway.Calls.Count);
        Assert.Equal(2, repository.ReadCalls);
    }

    [Fact]
    public async Task StartForDraftContractAsync_PersistenceFailure_ShouldRetryWithSameIdempotencyKey()
    {
        var workflowInstanceId = Guid.NewGuid();
        var contract = CreateContract(42);
        var repository = new FakeEmploymentContractRepository(contract)
        {
            PersistResult = false
        };
        var gateway = new FakeWorkflowEngineGateway((_, _) => Task.FromResult(workflowInstanceId));
        var service = new ContractWorkflowService(repository, gateway);

        var firstResult = await service.StartForDraftContractAsync(contract.Id, CancellationToken.None);

        Assert.True(firstResult.IsFailure);
        Assert.Equal("409", firstResult.Error.Code);
        Assert.Null(contract.WorkflowInstanceId);

        repository.PersistResult = true;

        var secondResult = await service.StartForDraftContractAsync(contract.Id, CancellationToken.None);

        Assert.True(secondResult.IsSuccess);
        Assert.Equal(workflowInstanceId, secondResult.Value);
        Assert.Equal(2, gateway.Calls.Count);
        Assert.Equal(gateway.Calls[0].IdempotencyKey, gateway.Calls[1].IdempotencyKey);
        Assert.Equal(gateway.Calls[0].BusinessReference, gateway.Calls[1].BusinessReference);
        Assert.Equal(workflowInstanceId, contract.WorkflowInstanceId);
    }

    [Fact]
    public async Task StartForDraftContractAsync_GatewayReturnsEmptyGuid_ShouldThrowWithoutPersisting()
    {
        var contract = CreateContract(42);
        var repository = new FakeEmploymentContractRepository(contract);
        var gateway = new FakeWorkflowEngineGateway((_, _) => Task.FromResult(Guid.Empty));
        var service = new ContractWorkflowService(repository, gateway);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.StartForDraftContractAsync(contract.Id, CancellationToken.None));

        Assert.Null(contract.WorkflowInstanceId);
        Assert.Equal(0, repository.PersistCalls);
    }

    [Fact]
    public async Task GetTasksForContractAsync_ContractWithWorkflow_ShouldReturnTasksFromGateway()
    {
        var workflowInstanceId = Guid.NewGuid();
        IReadOnlyCollection<WorkflowTaskResponse> expectedTasks =
        [
            new()
            {
                Id = Guid.NewGuid(),
                WorkflowInstanceId = workflowInstanceId,
                NodeCode = "MANAGER_APPROVAL",
                Type = "Approval",
                Status = "Pending",
                AvailableActions = ["Approve", "Reject"]
            }
        ];
        var repository = new FakeEmploymentContractRepository(null)
        {
            WorkflowReference = new ContractWorkflowReference(42, workflowInstanceId)
        };
        var gateway = new FakeWorkflowEngineGateway { Tasks = expectedTasks };
        var service = new ContractWorkflowService(repository, gateway);

        var result = await service.GetTasksForContractAsync(42, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Same(expectedTasks, result.Value);
        Assert.Equal(workflowInstanceId, Assert.Single(gateway.TaskReads));
        Assert.Equal(1, repository.WorkflowReferenceReads);
    }

    [Fact]
    public async Task GetTasksForContractAsync_ContractNotFound_ShouldReturnNotFoundWithoutCallingGateway()
    {
        var repository = new FakeEmploymentContractRepository(null);
        var gateway = new FakeWorkflowEngineGateway();
        var service = new ContractWorkflowService(repository, gateway);

        var result = await service.GetTasksForContractAsync(42, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("404", result.Error.Code);
        Assert.Empty(gateway.TaskReads);
    }

    [Fact]
    public async Task GetTasksForContractAsync_ContractWithoutWorkflow_ShouldReturnConflictWithoutCallingGateway()
    {
        var repository = new FakeEmploymentContractRepository(null)
        {
            WorkflowReference = new ContractWorkflowReference(42, null)
        };
        var gateway = new FakeWorkflowEngineGateway();
        var service = new ContractWorkflowService(repository, gateway);

        var result = await service.GetTasksForContractAsync(42, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("409", result.Error.Code);
        Assert.Empty(gateway.TaskReads);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task GetTasksForContractAsync_InvalidContractId_ShouldReturnBadRequest(int contractId)
    {
        var repository = new FakeEmploymentContractRepository(null);
        var gateway = new FakeWorkflowEngineGateway();
        var service = new ContractWorkflowService(repository, gateway);

        var result = await service.GetTasksForContractAsync(contractId, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("400", result.Error.Code);
        Assert.Equal(0, repository.WorkflowReferenceReads);
        Assert.Empty(gateway.TaskReads);
    }

    [Fact]
    public async Task CheckAuthorizationForContractAsync_ValidRequest_ShouldReturnWorkflowDecision()
    {
        var workflowInstanceId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var actorUserId = Guid.NewGuid();
        var expected = new WorkflowAuthorizationCheckResponse(true, "ALLOWED", "Actor is assigned.");
        var repository = new FakeEmploymentContractRepository(null)
        {
            WorkflowReference = new ContractWorkflowReference(42, workflowInstanceId)
        };
        var gateway = new FakeWorkflowEngineGateway { Authorization = expected };
        var service = new ContractWorkflowService(repository, gateway);

        var result = await service.CheckAuthorizationForContractAsync(
            42, taskId, "Approve", actorUserId, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(expected, result.Value);
        var call = Assert.Single(gateway.AuthorizationChecks);
        Assert.Equal(workflowInstanceId, call.WorkflowInstanceId);
        Assert.Equal(taskId, call.Request.TaskId);
        Assert.Equal("Approve", call.Request.Action);
        Assert.Equal(actorUserId, call.Request.ActorUserId);
    }

    [Fact]
    public async Task CheckAuthorizationForContractAsync_DeniedRequest_ShouldReturnDecisionAsSuccess()
    {
        var expected = new WorkflowAuthorizationCheckResponse(false, "NOT_ASSIGNED", "Actor is not assigned.");
        var repository = new FakeEmploymentContractRepository(null)
        {
            WorkflowReference = new ContractWorkflowReference(42, Guid.NewGuid())
        };
        var gateway = new FakeWorkflowEngineGateway { Authorization = expected };
        var service = new ContractWorkflowService(repository, gateway);

        var result = await service.CheckAuthorizationForContractAsync(
            42, Guid.NewGuid(), "Approve", Guid.NewGuid(), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.False(result.Value.IsAllowed);
        Assert.Equal("NOT_ASSIGNED", result.Value.ReasonCode);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task CheckAuthorizationForContractAsync_InvalidContractId_ShouldNotCallRepository(int contractId)
    {
        var repository = new FakeEmploymentContractRepository(null);
        var gateway = new FakeWorkflowEngineGateway();
        var service = new ContractWorkflowService(repository, gateway);

        var result = await service.CheckAuthorizationForContractAsync(
            contractId, Guid.NewGuid(), "Approve", Guid.NewGuid(), CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("400", result.Error.Code);
        Assert.Equal(0, repository.WorkflowReferenceReads);
        Assert.Empty(gateway.AuthorizationChecks);
    }

    [Fact]
    public async Task CheckAuthorizationForContractAsync_InvalidTaskActorOrAction_ShouldNotCallGateway()
    {
        var repository = new FakeEmploymentContractRepository(null)
        {
            WorkflowReference = new ContractWorkflowReference(42, Guid.NewGuid())
        };
        var gateway = new FakeWorkflowEngineGateway();
        var service = new ContractWorkflowService(repository, gateway);

        var invalidTask = await service.CheckAuthorizationForContractAsync(
            42, Guid.Empty, "Approve", Guid.NewGuid(), CancellationToken.None);
        var invalidActor = await service.CheckAuthorizationForContractAsync(
            42, Guid.NewGuid(), "Approve", Guid.Empty, CancellationToken.None);
        var invalidAction = await service.CheckAuthorizationForContractAsync(
            42, Guid.NewGuid(), " ", Guid.NewGuid(), CancellationToken.None);

        Assert.All(new[] { invalidTask, invalidActor, invalidAction },
            result => Assert.Equal("400", result.Error.Code));
        Assert.Empty(gateway.AuthorizationChecks);
    }

    [Fact]
    public async Task CheckAuthorizationForContractAsync_ContractNotFound_ShouldReturnNotFound()
    {
        var repository = new FakeEmploymentContractRepository(null);
        var gateway = new FakeWorkflowEngineGateway();
        var service = new ContractWorkflowService(repository, gateway);

        var result = await service.CheckAuthorizationForContractAsync(
            42, Guid.NewGuid(), "Approve", Guid.NewGuid(), CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("404", result.Error.Code);
        Assert.Empty(gateway.AuthorizationChecks);
    }

    [Fact]
    public async Task CheckAuthorizationForContractAsync_ContractWithoutWorkflow_ShouldReturnConflict()
    {
        var repository = new FakeEmploymentContractRepository(null)
        {
            WorkflowReference = new ContractWorkflowReference(42, null)
        };
        var gateway = new FakeWorkflowEngineGateway();
        var service = new ContractWorkflowService(repository, gateway);

        var result = await service.CheckAuthorizationForContractAsync(
            42, Guid.NewGuid(), "Approve", Guid.NewGuid(), CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("409", result.Error.Code);
        Assert.Empty(gateway.AuthorizationChecks);
    }

    [Fact]
    public async Task ExecuteActionForContractAsync_Approve_ShouldForwardNormalizedRequest()
    {
        var workflowInstanceId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var actorUserId = Guid.NewGuid();
        var repository = new FakeEmploymentContractRepository(null)
        {
            WorkflowReference = new ContractWorkflowReference(42, workflowInstanceId)
        };
        var gateway = new FakeWorkflowEngineGateway
        {
            Authorization = new WorkflowAuthorizationCheckResponse(true, "ALLOWED", "Actor is assigned.")
        };
        var service = new ContractWorkflowService(repository, gateway);

        var result = await service.ExecuteActionForContractAsync(
            42, taskId, " approve ", actorUserId, null, null, CancellationToken.None, Guid.NewGuid());

        Assert.True(result.IsSuccess);
        var call = Assert.Single(gateway.ExecutedActions);
        Assert.Equal(workflowInstanceId, call.WorkflowInstanceId);
        Assert.Equal(taskId, call.Request.TaskId);
        Assert.Equal("Approve", call.Request.Action);
        Assert.Equal(actorUserId, call.Request.ActorUserId);
        Assert.NotEqual(Guid.Empty, call.Request.ActionRequestId);
    }

    [Fact]
    public async Task ExecuteActionForContractAsync_Reject_ShouldPersistReasonBeforeForwardingWithoutSendingReason()
    {
        var workflowInstanceId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var actorUserId = Guid.NewGuid();
        var rejectionRepository = new FakeContractRejectionRepository();
        var repository = new FakeEmploymentContractRepository(null)
        {
            WorkflowReference = new ContractWorkflowReference(42, workflowInstanceId)
        };
        var gateway = new FakeWorkflowEngineGateway
        {
            Authorization = new WorkflowAuthorizationCheckResponse(true, "ALLOWED", "Actor is assigned.")
        };
        var service = new ContractWorkflowService(repository, gateway, rejectionRepository);

        var result = await service.ExecuteActionForContractAsync(
            42, taskId, "Reject", actorUserId, 7, null, CancellationToken.None);

        Assert.True(result.IsSuccess);
        var rejection = Assert.Single(rejectionRepository.Calls);
        Assert.Equal(42, rejection.ContractId);
        Assert.Equal(7, rejection.ReasonId);
        Assert.Equal(workflowInstanceId, rejection.WorkflowInstanceId);
        var call = Assert.Single(gateway.ExecutedActions);
        Assert.Equal("Reject", call.Request.Action);
        Assert.Equal(taskId, call.Request.TaskId);
        Assert.Equal(actorUserId, call.Request.ActorUserId);
    }

    [Fact]
    public async Task ExecuteActionForContractAsync_RejectRetry_ShouldReusePendingActionRequestIdWithoutPreflight()
    {
        var workflowInstanceId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var actorUserId = Guid.NewGuid();
        var actionRequestId = Guid.NewGuid();
        var rejectionRepository = new FakeContractRejectionRepository
        {
            ExistingActionRequestId = actionRequestId
        };
        var repository = new FakeEmploymentContractRepository(null)
        {
            WorkflowReference = new ContractWorkflowReference(42, workflowInstanceId)
        };
        var gateway = new FakeWorkflowEngineGateway();
        var service = new ContractWorkflowService(repository, gateway, rejectionRepository);

        var result = await service.ExecuteActionForContractAsync(
            42, taskId, "Reject", actorUserId, 7, null, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Empty(gateway.AuthorizationChecks);
        Assert.Empty(rejectionRepository.Calls);
        var call = Assert.Single(gateway.ExecutedActions);
        Assert.Equal(actionRequestId, call.Request.ActionRequestId);
    }

    [Fact]
    public async Task ExecuteActionForContractAsync_RejectUnauthorized_ShouldNotPersistOrExecute()
    {
        var repository = new FakeEmploymentContractRepository(null)
        {
            WorkflowReference = new ContractWorkflowReference(42, Guid.NewGuid())
        };
        var rejectionRepository = new FakeContractRejectionRepository();
        var gateway = new FakeWorkflowEngineGateway
        {
            Authorization = new WorkflowAuthorizationCheckResponse(false, "NOT_ASSIGNED", "Actor is not assigned.")
        };
        var service = new ContractWorkflowService(repository, gateway, rejectionRepository);

        var result = await service.ExecuteActionForContractAsync(
            42, Guid.NewGuid(), "Reject", Guid.NewGuid(), 7, null, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("403", result.Error.Code);
        Assert.Empty(rejectionRepository.Calls);
        Assert.Empty(gateway.ExecutedActions);
    }

    [Fact]
    public async Task ExecuteActionForContractAsync_RejectWithoutReason_ShouldNotCallPersistenceOrGateway()
    {
        var repository = new FakeEmploymentContractRepository(null)
        {
            WorkflowReference = new ContractWorkflowReference(42, Guid.NewGuid())
        };
        var rejectionRepository = new FakeContractRejectionRepository();
        var gateway = new FakeWorkflowEngineGateway();
        var service = new ContractWorkflowService(repository, gateway, rejectionRepository);

        var result = await service.ExecuteActionForContractAsync(
            42, Guid.NewGuid(), "Reject", Guid.NewGuid(), null, null, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("400", result.Error.Code);
        Assert.Empty(rejectionRepository.Calls);
        Assert.Empty(gateway.ExecutedActions);
    }

    [Fact]
    public async Task ExecuteActionForContractAsync_ApproveWithRejectionReason_ShouldReturnBadRequest()
    {
        var repository = new FakeEmploymentContractRepository(null);
        var gateway = new FakeWorkflowEngineGateway();
        var service = new ContractWorkflowService(repository, gateway);

        var result = await service.ExecuteActionForContractAsync(
            42, Guid.NewGuid(), "Approve", Guid.NewGuid(), 7, null, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("400", result.Error.Code);
        Assert.Empty(gateway.ExecutedActions);
    }

    [Theory]
    [InlineData("SendBack")]
    [InlineData("Cancel")]
    [InlineData("")]
    [InlineData(" ")]
    public async Task ExecuteActionForContractAsync_UnsupportedAction_ShouldReturnBadRequest(string action)
    {
        var repository = new FakeEmploymentContractRepository(null);
        var gateway = new FakeWorkflowEngineGateway();
        var service = new ContractWorkflowService(repository, gateway);

        var result = await service.ExecuteActionForContractAsync(
            42, Guid.NewGuid(), action, Guid.NewGuid(), null, null, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("400", result.Error.Code);
        Assert.Equal(0, repository.WorkflowReferenceReads);
        Assert.Empty(gateway.ExecutedActions);
    }

    [Fact]
    public async Task ExecuteActionForContractAsync_InvalidTaskOrActor_ShouldNotCallGateway()
    {
        var repository = new FakeEmploymentContractRepository(null)
        {
            WorkflowReference = new ContractWorkflowReference(42, Guid.NewGuid())
        };
        var gateway = new FakeWorkflowEngineGateway();
        var service = new ContractWorkflowService(repository, gateway);

        var invalidTask = await service.ExecuteActionForContractAsync(
            42, Guid.Empty, "Approve", Guid.NewGuid(), null, null, CancellationToken.None);
        var invalidActor = await service.ExecuteActionForContractAsync(
            42, Guid.NewGuid(), "Approve", Guid.Empty, null, null, CancellationToken.None);

        Assert.Equal("400", invalidTask.Error.Code);
        Assert.Equal("400", invalidActor.Error.Code);
        Assert.Empty(gateway.ExecutedActions);
    }

    [Fact]
    public async Task ExecuteActionForContractAsync_ContractNotFound_ShouldReturnNotFound()
    {
        var repository = new FakeEmploymentContractRepository(null);
        var gateway = new FakeWorkflowEngineGateway();
        var service = new ContractWorkflowService(repository, gateway);

        var result = await service.ExecuteActionForContractAsync(
            42, Guid.NewGuid(), "Approve", Guid.NewGuid(), null, null, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("404", result.Error.Code);
        Assert.Empty(gateway.ExecutedActions);
    }

    [Fact]
    public async Task ExecuteActionForContractAsync_ContractWithoutWorkflow_ShouldReturnConflict()
    {
        var repository = new FakeEmploymentContractRepository(null)
        {
            WorkflowReference = new ContractWorkflowReference(42, null)
        };
        var gateway = new FakeWorkflowEngineGateway();
        var service = new ContractWorkflowService(repository, gateway);

        var result = await service.ExecuteActionForContractAsync(
            42, Guid.NewGuid(), "Approve", Guid.NewGuid(), null, null, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("409", result.Error.Code);
        Assert.Empty(gateway.ExecutedActions);
    }

    [Fact]
    public async Task ExecuteActionForContractAsync_GatewayThrows_ShouldPropagateFailure()
    {
        var repository = new FakeEmploymentContractRepository(null)
        {
            WorkflowReference = new ContractWorkflowReference(42, Guid.NewGuid())
        };
        var gateway = new FakeWorkflowEngineGateway
        {
            Authorization = new WorkflowAuthorizationCheckResponse(true, "ALLOWED", "Actor is assigned."),
            ExecuteActionException = new HttpRequestException("WorkflowEngine rejected the action.")
        };
        var service = new ContractWorkflowService(repository, gateway);
        var actionRequestId = Guid.NewGuid();
        
        await Assert.ThrowsAsync<HttpRequestException>(() =>
            service.ExecuteActionForContractAsync(
                42, Guid.NewGuid(), "Approve", Guid.NewGuid(), null, null, CancellationToken.None, actionRequestId));
    }

    [Fact]
    public async Task ExecuteActionForContractAsync_RejectPersistenceFails_ShouldNotExecuteWorkflowAction()
    {
        var repository = new FakeEmploymentContractRepository(null)
        {
            WorkflowReference = new ContractWorkflowReference(42, Guid.NewGuid())
        };
        var rejectionRepository = new FakeContractRejectionRepository
        {
            Exception = new InvalidOperationException("Invalid rejection reason.")
        };
        var gateway = new FakeWorkflowEngineGateway
        {
            Authorization = new WorkflowAuthorizationCheckResponse(true, "ALLOWED", "Actor is assigned.")
        };
        var service = new ContractWorkflowService(repository, gateway, rejectionRepository);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ExecuteActionForContractAsync(
                42, Guid.NewGuid(), "Reject", Guid.NewGuid(), 7, null, CancellationToken.None));

        Assert.Empty(gateway.ExecutedActions);
    }

    private static EmploymentContract CreateContract(
        int id,
        EmploymentContractStatus status = EmploymentContractStatus.Draft) =>
        new()
        {
            Id = id,
            Status = status
        };

    private sealed class FakeWorkflowEngineGateway : IWorkflowEngineGateway
    {
        private readonly Func<StartContractWorkflowRequest, CancellationToken, Task<Guid>> _start;

        public FakeWorkflowEngineGateway(
            Func<StartContractWorkflowRequest, CancellationToken, Task<Guid>>? start = null)
        {
            _start = start ?? ((_, _) => Task.FromResult(Guid.NewGuid()));
        }

        public List<StartContractWorkflowRequest> Calls { get; } = [];
        public List<Guid> TaskReads { get; } = [];
        public IReadOnlyCollection<WorkflowTaskResponse> Tasks { get; init; } = [];

        public Task<Guid> StartAsync(
            StartContractWorkflowRequest request,
            CancellationToken cancellationToken)
        {
            Calls.Add(request);
            return _start(request, cancellationToken);
        }

        public Task<IReadOnlyCollection<WorkflowTaskResponse>> GetTasksAsync(
            Guid workflowInstanceId,
            CancellationToken cancellationToken)
        {
            TaskReads.Add(workflowInstanceId);
            return Task.FromResult(Tasks);
        }

        public List<(Guid WorkflowInstanceId, CheckWorkflowAuthorizationRequest Request)> AuthorizationChecks { get; } = [];
        public WorkflowAuthorizationCheckResponse Authorization { get; init; } =
            new(false, "NOT_CONFIGURED", "Authorization response was not configured.");

        public Task<WorkflowAuthorizationCheckResponse> CheckAuthorizationAsync(
            Guid workflowInstanceId,
            CheckWorkflowAuthorizationRequest request,
            CancellationToken cancellationToken)
        {
            AuthorizationChecks.Add((workflowInstanceId, request));
            return Task.FromResult(Authorization);
        }

        public List<(Guid WorkflowInstanceId, ExecuteWorkflowActionRequest Request)> ExecutedActions { get; } = [];
        public Exception? ExecuteActionException { get; init; }

        public Task ExecuteActionAsync(
            Guid workflowInstanceId,
            ExecuteWorkflowActionRequest request,
            CancellationToken cancellationToken)
        {
            if (ExecuteActionException is not null)
                return Task.FromException(ExecuteActionException);

            ExecutedActions.Add((workflowInstanceId, request));
            return Task.CompletedTask;
        }
    }

    private sealed class FakeContractRejectionRepository : IContractRejectionRepository
    {
        public List<(int ContractId, int ReasonId, string? OtherReasonText, Guid WorkflowInstanceId, Guid TaskId, Guid ActorUserId, Guid ActionRequestId)> Calls { get; } = [];
        public Exception? Exception { get; init; }
        public Guid? ExistingActionRequestId { get; set; }

        public Task<Guid?> GetExistingActionRequestIdAsync(
            int contractId,
            Guid workflowInstanceId,
            Guid workflowTaskId,
            Guid requestedByUserId,
            int rejectionReasonId,
            string? otherReasonText,
            CancellationToken cancellationToken) =>
            Task.FromResult(ExistingActionRequestId);

        public Task<Guid> CreatePendingAsync(
            int contractId,
            int rejectionReasonId,
            string? otherReasonText,
            Guid workflowInstanceId,
            Guid workflowTaskId,
            Guid requestedByUserId,
            Guid actionRequestId,
            CancellationToken cancellationToken)
        {
            if (Exception is not null)
                return Task.FromException<Guid>(Exception);

            Calls.Add((contractId, rejectionReasonId, otherReasonText, workflowInstanceId,
                workflowTaskId, requestedByUserId, actionRequestId));
            return Task.FromResult(actionRequestId);
        }
    }

    private sealed class FakeEmploymentContractRepository : IEmploymentContractRepository
    {
        private readonly EmploymentContract? _contract;

        public FakeEmploymentContractRepository(EmploymentContract? contract)
        {
            _contract = contract;
        }

        public int ReadCalls { get; private set; }
        public int PersistCalls { get; private set; }
        public int WorkflowReferenceReads { get; private set; }
        public ContractWorkflowReference? WorkflowReference { get; set; }
        public bool PersistResult { get; set; } = true;
        public Action? OnPersistAttempt { get; set; }

        public Task<EmploymentContract?> GetForWorkflowStartAsync(
            int contractId,
            CancellationToken cancellationToken)
        {
            ReadCalls++;
            return Task.FromResult(_contract?.Id == contractId ? _contract : null);
        }

        public Task<IReadOnlyList<EmploymentContract>> GetForEmployeeAsync(
            int employeeId,
            CancellationToken cancellationToken)
        {
            IReadOnlyList<EmploymentContract> contracts =
                _contract is not null && _contract.EmployeeId == employeeId
                    ? [_contract]
                    : [];
            return Task.FromResult(contracts);
        }

        public Task<EmploymentContract?> GetForEmployeeAsync(
            int contractId,
            int employeeId,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(
                _contract?.Id == contractId && _contract.EmployeeId == employeeId
                    ? _contract
                    : null);
        }

        public Task<ContractWorkflowReference?> GetWorkflowReferenceAsync(
            int contractId,
            CancellationToken cancellationToken)
        {
            WorkflowReferenceReads++;
            return Task.FromResult(
                WorkflowReference?.ContractId == contractId ? WorkflowReference : null);
        }

        public Task<bool> TrySetWorkflowInstanceIdAsync(
            int contractId,
            Guid workflowInstanceId,
            CancellationToken cancellationToken)
        {
            PersistCalls++;
            OnPersistAttempt?.Invoke();

            if (!PersistResult || _contract is null || _contract.Id != contractId)
                return Task.FromResult(false);

            if (_contract.WorkflowInstanceId is not null)
                return Task.FromResult(false);

            _contract.WorkflowInstanceId = workflowInstanceId;
            return Task.FromResult(true);
        }

        public Task<string> GetContractNumberAsync(
            bool isTehran,
            DateOnly contractDate,
            CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();

        public Task<DateOnly?> GetLatestValidContractEndDateAsync(
            int employeeId,
            CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();

        public Task<Result<EmploymentContract>> SaveContractWithGeneratedContractNumberAsync(
            EmploymentContract contract,
            CancellationToken cancellationToken = default) =>
            throw new NotImplementedException();
    }
}
