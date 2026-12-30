using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SinaHRM.WebUI.Models.ContractManagement;
using SinaHRM.WebUI.Services.Interfaces;

namespace SinaHRM.WebUI.Pages.ContractManagement;

public sealed class PersonnelListModel(
    IContractManagementApiClient contractApiClient,
    ILogger<PersonnelListModel> logger) : PageModel
{
    public IReadOnlyList<PersonnelListItemDto> Personnel { get; private set; } = [];

    public string? ErrorMessage { get; private set; }

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        try
        {
            Personnel = await contractApiClient.GetAllPersonnelAsync(cancellationToken);
        }
        catch (HttpRequestException exception)
        {
            logger.LogError(exception, "Failed to retrieve personnel from the API.");
            ErrorMessage = "Unable to load personnel. Please try again.";
        }
    }

    public async Task<IActionResult> OnPostStartContractProcessAsync(
        [FromBody] List<int>? personnelIds,
        CancellationToken cancellationToken)
    {
        if (personnelIds is null || personnelIds.Count == 0 || personnelIds.Any(id => id <= 0))
            return BadRequest("حداقل یک پرسنل معتبر باید انتخاب شود.");

        try
        {
            var result = await contractApiClient.StartContractProcess(
                personnelIds,
                cancellationToken);

            return Content(result, "text/html; charset=utf-8");
        }
        catch (HttpRequestException exception)
        {
            logger.LogError(exception, "Failed to start contract process for selected personnel.");
            return StatusCode(
                StatusCodes.Status502BadGateway,
                new { message = "ارتباط با سرویس شروع فرایند قرارداد برقرار نشد." });
        }
    }
}
