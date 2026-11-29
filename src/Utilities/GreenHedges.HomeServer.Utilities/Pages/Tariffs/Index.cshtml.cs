using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using GreenHedges.HomeServer.Utilities.Data;
using GreenHedges.HomeServer.Utilities.Models;
using GreenHedges.HomeServer.Utilities.Services.Bills;
using GreenHedges.HomeServer.Utilities.ViewModels;

namespace GreenHedges.HomeServer.Utilities.Pages.Tariffs;

/// <summary>
/// Each utility's tariffs, unit rates, standing charges, VAT and (gas) calorific values over time, worked out from the
/// imported statements and the rates entered by hand; adding a rate or tariff by hand; and reading the statements
/// again for what older imports didn't keep.
/// </summary>
public class IndexModel(AppDbContext db, TariffRates rates, StatementImporter importer) : PageModel
{
    public TariffRatesView Rates { get; private set; } = null!;

    [BindProperty]
    public RateInput NewRate { get; set; } = new();

    [BindProperty]
    public TariffInput NewTariff { get; set; } = new();

    /// <summary>Which form was posted and refused, so only it shows what was typed.</summary>
    public string? Posted { get; private set; }

    public async Task OnGetAsync() => Rates = await rates.LoadAsync();

    public async Task<IActionResult> OnPostAddRateAsync()
    {
        Posted = $"rate-{NewRate.Utility}-{NewRate.Service}";
        ModelState.Remove("NewTariff.Name");
        ModelState.Remove("NewTariff.StartsOn");
        if (await RateRules.AccountIdAsync(db, NewRate.Utility) is not { } accountId)
            ModelState.AddModelError(string.Empty, "Import a statement first: rates are entered for its account.");
        else
            await RateRules.CheckAsync(db, accountId, NewRate, null, ModelState, nameof(NewRate));
        if (!ModelState.IsValid) return await PageAsync();

        db.EnteredRates.Add(new EnteredRate
        {
            AccountId = (await RateRules.AccountIdAsync(db, NewRate.Utility))!.Value,
            Utility = NewRate.Utility, Service = NewRate.Service, Kind = NewRate.Kind, From = NewRate.From!.Value, Value = NewRate.Value!.Value
        });
        await db.SaveChangesAsync();
        TempData["Message"] = $"Added the {RateRules.Describe(NewRate.Utility, NewRate.Service, NewRate.Kind)} from {BillsFormat.Date(NewRate.From!.Value)}.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostAddTariffAsync()
    {
        Posted = $"tariff-{NewTariff.Utility}";
        ModelState.Remove("NewRate.From");
        ModelState.Remove("NewRate.Value");
        var accountId = await RateRules.AccountIdAsync(db, NewTariff.Utility);
        if (accountId is null) ModelState.AddModelError(string.Empty, "Import a statement first: tariffs are entered for its account.");
        RateRules.Check(NewTariff, ModelState, nameof(NewTariff));
        if (!ModelState.IsValid) return await PageAsync();

        db.EnteredTariffs.Add(new EnteredTariff
        {
            AccountId = accountId!.Value, Utility = NewTariff.Utility, Name = NewTariff.Name!.Trim(),
            StartsOn = NewTariff.StartsOn!.Value, EndsOn = NewTariff.EndsOn, ExitFee = NewTariff.ExitFee
        });
        await db.SaveChangesAsync();
        TempData["Message"] = $"Added the {NewTariff.Utility.ToString().ToLowerInvariant()} tariff {NewTariff.Name!.Trim()}.";
        return RedirectToPage();
    }

    /// <summary>Reads every statement's PDF again for its tariffs and VAT (never its lines).</summary>
    public async Task<IActionResult> OnPostReadAgainAsync()
    {
        var (updated, skipped) = await importer.ReadAgainAsync();
        TempData["Message"] = $"Read {BillsFormat.Plural(updated, "statement", "statements")} again" +
                              (skipped > 0 ? $"; {skipped} couldn't be and {(skipped == 1 ? "was" : "were")} left as they were" : "") + ".";
        return RedirectToPage();
    }

    private async Task<PageResult> PageAsync()
    {
        Rates = await rates.LoadAsync();
        return Page();
    }
}
