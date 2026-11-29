using Microsoft.AspNetCore.Mvc;
using GreenHedges.HomeServer.Utilities.Data;
using GreenHedges.HomeServer.Utilities.Models;
using GreenHedges.HomeServer.Utilities.Services;
using GreenHedges.HomeServer.Utilities.Services.Bills;
using GreenHedges.HomeServer.Utilities.ViewModels;

namespace GreenHedges.HomeServer.Utilities.Pages.Readings;

/// <summary>A utility's page: the form to add a reading, its readings with their figures worked out (latest first), and its meters.</summary>
public class IndexModel(AppDbContext db, UtilityReadings readings, CostsLoader costs) : UtilityPageModel(db)
{
    [BindProperty]
    public ReadingInput Reading { get; set; } = new();

    public UtilityHistory History { get; private set; } = null!;

    /// <summary>Electricity's and gas's costs, billed and calculated; null for water, or with no statements.</summary>
    public UtilityCostsResult? Costs { get; private set; }

    /// <summary>The chart's data (<see cref="UtilityChart"/>); null with too few readings to draw one.</summary>
    public string? ChartJson => UtilityChart.For(History);

    /// <summary>
    /// The chart of each month over the years' data (<see cref="UtilityChart.ByMonth"/>), for gas, whose use follows the
    /// seasons; null for the others, or with fewer than two years to compare.
    /// </summary>
    public string? ByMonthChartJson => Type == UtilityType.Gas ? UtilityChart.ByMonth(History) : null;

    public async Task<IActionResult> OnGetAsync()
    {
        if (!LoadUtility()) return NotFound();
        History = await readings.LoadAsync(Type);
        Costs = await costs.LoadAsync(Type);
        Reading.Date = Today;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!LoadUtility()) return NotFound();

        var meterId = await ReadingRules.CheckAsync(Db, Type, Reading, null, Today, ModelState);
        if (!ModelState.IsValid || meterId is null)
        {
            History = await readings.LoadAsync(Type);
            Costs = await costs.LoadAsync(Type);
            return Page();
        }

        var reading = new Reading { Date = Reading.Date, Value = Reading.Value!.Value };
        if (meterId == 0)
            // The utility's first reading: its first meter comes with it, with no known start.
            Db.Meters.Add(new Meter { Utility = Type, Unit = Type.DefaultUnit(), Readings = [reading] });
        else
        {
            reading.MeterId = meterId.Value;
            Db.Readings.Add(reading);
        }
        await Db.SaveChangesAsync();

        TempData["Message"] = $"Added the {Lower} reading for {reading.Date:d}.";
        return RedirectToUtility();
    }
}
