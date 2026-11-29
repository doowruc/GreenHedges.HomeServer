using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using GreenHedges.HomeServer.Common.Web.Data;
using GreenHedges.HomeServer.Utilities.Data;
using GreenHedges.HomeServer.Utilities.ViewModels;

namespace GreenHedges.HomeServer.Utilities.Pages.Tariffs;

/// <summary>Edits or deletes a tariff entered by hand. Its utility stays as it is.</summary>
public class TariffModel(AppDbContext db) : PageModel
{
    [BindProperty]
    public TariffInput Tariff { get; set; } = new();

    public async Task<IActionResult> OnGetAsync(int id)
    {
        var tariff = await db.EnteredTariffs.Where(t => t.Id == id)
            .Select(t => new TariffInput { Utility = t.Utility, Name = t.Name, StartsOn = t.StartsOn, EndsOn = t.EndsOn, ExitFee = t.ExitFee, RowVersion = t.RowVersion })
            .FirstOrDefaultAsync();
        if (tariff is null) return NotFound();
        Tariff = tariff;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int id)
    {
        var existing = await db.EnteredTariffs.FirstOrDefaultAsync(t => t.Id == id);
        if (existing is null) return NotFound();
        Tariff.Utility = existing.Utility;

        RateRules.Check(Tariff, ModelState, nameof(Tariff));
        if (!ModelState.IsValid) return Page();

        existing.Name = Tariff.Name!.Trim();
        existing.StartsOn = Tariff.StartsOn!.Value;
        existing.EndsOn = Tariff.EndsOn;
        existing.ExitFee = Tariff.ExitFee;
        if (!await db.TrySaveEditAsync(existing, Tariff.RowVersion))
        {
            if (db.Entry(existing).State == EntityState.Detached) return NotFound();
            ModelState.AddModelError(string.Empty,
                "Someone changed this tariff after you opened it, so your changes haven't been saved. " +
                "Reload the page to see the latest version, or save again to overwrite it with yours.");
            Tariff.RowVersion = existing.RowVersion;
            ModelState.Remove("Tariff.RowVersion");
            return Page();
        }

        TempData["Message"] = $"Updated the {existing.Utility.ToString().ToLowerInvariant()} tariff {existing.Name}.";
        return RedirectToPage("Index");
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        if (await db.EnteredTariffs.Where(t => t.Id == id).ExecuteDeleteAsync() == 0) return NotFound();
        TempData["Message"] = "Tariff deleted.";
        return RedirectToPage("Index");
    }
}
