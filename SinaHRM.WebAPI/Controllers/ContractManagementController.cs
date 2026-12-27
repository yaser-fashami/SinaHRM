using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SinaHRM.Application.ContractManagement.DTOs;
using SinaHRM.Application.ContractManagement.Interfaces;
using SinaHRM.WebAPI.Authorization;
using System.Text.Json;

namespace SinaHRM.API.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/ContractManagement")]
[Authorize]
public class ContractManagementController : ControllerBase
{
    private readonly IContractManagementService _cmService;

    public ContractManagementController(IContractManagementService cmService)
    {
        _cmService = cmService;
    }

    #region Personnel
    [Authorize(Policy = SinaAuthorizationPolicies.PersonnelReadAll)]
    [HttpGet("GetAllPersonnels")]
    public async Task<ActionResult<IReadOnlyList<PersonnelListItemDto>>> GetAllPersonnels(CancellationToken cancellationToken)
    {
        var personnels = await _cmService.GetAllPersonnelAsync(cancellationToken);
        return Ok(personnels.Value);
    }

    [Authorize(Policy = SinaAuthorizationPolicies.PersonnelReadAll)]
    [HttpGet("GetPersonnel")]
    public async Task<ActionResult<IReadOnlyList<PersonnelListItemDto>>> GetPersonnel(int id)
    {
        var personnel = await _cmService.GetPersonnelDetailByIdAsync(id);
        return Ok(personnel.Value);
    }

    [Authorize(Policy = SinaAuthorizationPolicies.ContractTemplateManage)]
    [HttpGet("GetHRContractTemplate")]
    public async Task<ActionResult<IReadOnlyList<PersonnelListItemDto>>> HRContractTemplate(string code)
    {
        var result = await _cmService.GetEmploymentContractTemplate(code);
        return Ok(result.Value.TemplateText);
    }

    [Authorize(Policy = SinaAuthorizationPolicies.ContractTemplateManage)]
    [HttpPost("SaveCT")]
    public async Task<ActionResult> SaveContractTemplate([FromBody] JsonDocument body)
    {
        var result = await _cmService.SaveContractTemplate(body);
        if (result.IsSuccess)
        {
            return Ok();
        }

        return Problem(
            title: "Internal Server Error",
            detail: result.Error.Message,
            statusCode: StatusCodes.Status500InternalServerError);
    }

    [Authorize(Policy = SinaAuthorizationPolicies.ContractCreate)]
    [HttpPost("StartContractProcess")]
    public async Task<ActionResult> StartContractProcess([FromBody] List<int> ids, CancellationToken cancellationToken)
    {
        var result = await _cmService.CreateContract(ids, cancellationToken);
        if (result.IsSuccess)
        {
            return Ok(result.Message);
        }

        return Problem(
            title: "Internal Server Error",
            detail: result.Error.Message,
            statusCode: StatusCodes.Status500InternalServerError);
    }
    #endregion

    #region Contract
    [Authorize(Policy = SinaAuthorizationPolicies.ContractReadAll)]
    [HttpGet("GetAllContracts")]
    public async Task<ActionResult<IReadOnlyList<ContractListItemDto>>> GetAllContracts(CancellationToken cancellationToken)
    {
        var result = await _cmService.GetAllContractAsync(cancellationToken);
        if (result.IsSuccess)
        {
            return Ok(result.Value);
        }

        return Problem(
            title: "Internal Server Error",
            detail: result.Error.Message,
            statusCode: StatusCodes.Status500InternalServerError);
    }

    [Authorize(Policy = SinaAuthorizationPolicies.ContractReadAll)]
    [HttpGet("contract-viewer")]
    public async Task<ActionResult> ContractViewer(int id, CancellationToken cancellationToken)
    {
        var result = await _cmService.GetContractById(id, cancellationToken);
        if (result.IsSuccess)
        {
            return Ok(result.Value);
        }

        return Problem(
            title: "Internal Server Error",
            detail: result.Error.Message,
            statusCode: StatusCodes.Status500InternalServerError);
    }

    [Authorize(Policy = SinaAuthorizationPolicies.ContractReadOwn)]
    [HttpGet("my-contracts")]
    public async Task<ActionResult<IReadOnlyList<OwnEmploymentContractListItemDto>>> GetMyContracts(
        CancellationToken cancellationToken)
    {
        var result = await _cmService.GetMyContractsAsync(cancellationToken);
        if (result.IsSuccess)
        {
            return Ok(result.Value);
        }

        return result.Error.Code == "403"
            ? Forbid()
            : Problem(
                title: "Unable to retrieve own contracts",
                detail: result.Error.Message,
                statusCode: result.Error.Code == "404"
                    ? StatusCodes.Status404NotFound
                    : StatusCodes.Status400BadRequest);
    }

    [Authorize(Policy = SinaAuthorizationPolicies.ContractReadOwn)]
    [HttpGet("my-contracts/{id:int}")]
    public async Task<ActionResult<OwnEmploymentContractDetailsDto>> GetMyContract(
        int id,
        CancellationToken cancellationToken)
    {
        var result = await _cmService.GetMyContractAsync(id, cancellationToken);
        if (result.IsSuccess)
        {
            return Ok(result.Value);
        }

        return result.Error.Code switch
        {
            "403" => Forbid(),
            "404" => NotFound(),
            _ => BadRequest(new ProblemDetails
            {
                Title = "Unable to retrieve own contract",
                Detail = result.Error.Message,
                Status = StatusCodes.Status400BadRequest
            })
        };
    }

    [Authorize(Policy = SinaAuthorizationPolicies.HrContractKpiRead)]
    [HttpGet("GetHRContractKPIs")]
    public async Task<ActionResult> GetHRContractKPIs()
    {
        var result = await _cmService.GetHRContractKPIs();
        if (result.IsSuccess)
        {
            return Ok(result.Value);
        }

        return Problem(
            title: "Internal Server Error",
            detail: result.Error.Message,
            statusCode: StatusCodes.Status500InternalServerError);
    }
    #endregion
}
