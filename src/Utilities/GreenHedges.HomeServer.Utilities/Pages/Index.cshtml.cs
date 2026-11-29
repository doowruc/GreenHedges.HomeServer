using Microsoft.AspNetCore.Mvc.RazorPages;
using GreenHedges.HomeServer.Utilities.Models;
using GreenHedges.HomeServer.Utilities.Services;
using GreenHedges.HomeServer.Utilities.Services.Bills;

namespace GreenHedges.HomeServer.Utilities.Pages;

/// <summary>The dashboard: each utility's latest reading and what was used a day up to it, and electricity's and gas's cost since the last statement.</summary>
public class IndexModel(UtilityReadings readings, CostsLoader costs) : PageModel
{
    public List<UtilityHistory> Utilities { get; private set; } = [];

    /// <summary>Electricity's and gas's costs; empty with no statements.</summary>
    public Dictionary<UtilityType, UtilityCostsResult> Costs { get; private set; } = [];

    public async Task OnGetAsync()
    {
        Utilities = await readings.LoadAllAsync();
        Costs = await costs.LoadAllAsync();
    }
}
