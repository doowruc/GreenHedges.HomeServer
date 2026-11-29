using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using GreenHedges.HomeServer.Utilities.Services.Bills;

namespace GreenHedges.HomeServer.Utilities.Pages.Tariffs;

/// <summary>
/// Each utility's tariffs, unit rates, standing charges, VAT and (gas) calorific values over time, worked out from the
/// imported statements; and reading the statements again for what older imports didn't keep.
/// </summary>
public class IndexModel(TariffRates rates, StatementImporter importer) : PageModel
{
    public TariffRatesView Rates { get; private set; } = null!;

    public async Task OnGetAsync() => Rates = await rates.LoadAsync();

    /// <summary>Reads every statement's PDF again for its tariffs and VAT (never its lines).</summary>
    public async Task<IActionResult> OnPostReadAgainAsync()
    {
        var (updated, skipped) = await importer.ReadAgainAsync();
        TempData["Message"] = $"Read {BillsFormat.Plural(updated, "statement", "statements")} again" +
                              (skipped > 0 ? $"; {skipped} couldn't be and {(skipped == 1 ? "was" : "were")} left as they were" : "") + ".";
        return RedirectToPage();
    }
}
