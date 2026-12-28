using Microsoft.AspNetCore.Mvc.RazorPages;
using SinaHRM.WebUI.Models.ContractManagement;
using SinaHRM.WebUI.Services.Interfaces;

namespace SinaHRM.WebUI.Pages.ContractManagement;

public class HRContractsModel(IContractManagementApiClient contractApiClient) : PageModel
{
    public IReadOnlyList<ContractListItemDto> Contracts { get; private set; } = [];
    public short DraftKpi { get; private set; }
    public short ActiveKpi { get; private set; }
    public short WaitingToSignKpi { get; private set; }

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        Contracts = await contractApiClient.GetAllContractAsync(cancellationToken);
        var kpis = await contractApiClient.GetHRContractKPIsAsync();

        DraftKpi = kpis.ElementAtOrDefault(0);
        ActiveKpi = kpis.ElementAtOrDefault(1);
        WaitingToSignKpi = kpis.ElementAtOrDefault(2);
    }
}
