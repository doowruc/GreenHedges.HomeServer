using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using GreenHedges.HomeServer.Common.Web.Data;
using GreenHedges.HomeServer.Utilities.Data;
using GreenHedges.HomeServer.Utilities.Services.Bills;
using GreenHedges.HomeServer.Utilities.ViewModels;

namespace GreenHedges.HomeServer.Utilities.Pages.Tariffs;

/// <summary>Edits or deletes a rate entered by hand. Its utility and kind stay as they are.</summary>
public class RateModel(AppDbContext db) : PageModel
{
    [BindProperty]
    public RateInput Rate { get; set; } = new();

    public async Task<IActionResult> OnGetAsync(int id)
    {
        var rate = await db.EnteredRates.Where(r => r.Id == id)
            .Select(r => new RateInput { Utility = r.Utility, Service = r.Service, Kind = r.Kind, From = r.From, Value = r.Value, RowVersion = r.RowVersion })
            .FirstOrDefaultAsync();
        if (rate is null) return NotFound();
        Rate = rate;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int id)
    {
        var existing = await db.EnteredRates.FirstOrDefaultAsync(r => r.Id == id);
        if (existing is null) return NotFound();
        (Rate.Utility, Rate.Service, Rate.Kind) = (existing.Utility, existing.Service, existing.Kind);

        await RateRules.CheckAsync(db, existing.AccountId, Rate, id, ModelState, nameof(Rate));
        if (!ModelState.IsValid) return Page();

        existing.From = Rate.From!.Value;
        existing.Value = Rate.Value!.Value;
        if (!await db.TrySaveEditAsync(existing, Rate.RowVersion))
        {
            if (db.Entry(existing).State == EntityState.Detached) return NotFound();
            ModelState.AddModelError(string.Empty,
                "Someone changed this rate after you opened it, so your changes haven't been saved. " +
                "Reload the page to see the latest version, or save again to overwrite it with yours.");
            Rate.RowVersion = existing.RowVersion;
            ModelState.Remove("Rate.RowVersion");
            return Page();
        }

        TempData["Message"] = $"Updated the {RateRules.Describe(existing.Utility, existing.Service, existing.Kind)} from {BillsFormat.Date(existing.From)}.";
        return RedirectToPage("Index");
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        if (await db.EnteredRates.Where(r => r.Id == id).ExecuteDeleteAsync() == 0) return NotFound();
        TempData["Message"] = "Rate deleted.";
        return RedirectToPage("Index");
    }
}
