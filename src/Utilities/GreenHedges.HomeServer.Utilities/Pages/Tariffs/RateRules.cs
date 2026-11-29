using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;
using GreenHedges.HomeServer.Utilities.Data;
using GreenHedges.HomeServer.Utilities.Models;
using GreenHedges.HomeServer.Utilities.Services.Statements;
using GreenHedges.HomeServer.Utilities.ViewModels;

namespace GreenHedges.HomeServer.Utilities.Pages.Tariffs;

/// <summary>What an entered rate or tariff must be, beyond its fields' own checks.</summary>
public static class RateRules
{
    /// <summary>The account rates are entered for: the energy supplier's, made by the first import.</summary>
    public static Task<int?> AccountIdAsync(AppDbContext db) =>
        db.Accounts.Where(a => a.Supplier == Supplier.BritishGas).Select(a => (int?)a.Id).FirstOrDefaultAsync();

    /// <summary>The highest a kind of rate can be, and how it's shown.</summary>
    public static (decimal Max, string Unit) Limits(RateKind kind) => kind switch
    {
        RateKind.Vat => (100m, "%"),
        _ => (1_000m, kind == RateKind.UnitRate ? "p per kWh" : "p per day")
    };

    public static string Name(RateKind kind) => kind switch
    {
        RateKind.UnitRate => "unit rate",
        RateKind.StandingCharge => "standing charge",
        _ => "VAT rate"
    };

    /// <summary>A rate in its kind's range, and the only one of its kind for its utility from its date.</summary>
    public static async Task CheckAsync(AppDbContext db, int accountId, RateInput input, int? id, ModelStateDictionary modelState, string prefix)
    {
        if (!TariffHistoryUtilities.Contains(input.Utility)) modelState.AddModelError(string.Empty, "Rates are only for electricity and gas.");
        var (max, unit) = Limits(input.Kind);
        if (input.Value is < 0 || input.Value > max)
            modelState.AddModelError($"{prefix}.Value", $"The {Name(input.Kind)} must be between 0 and {max:#,0} {unit}.");
        if (input.Value is { } v && Math.Round(v, 3) != v)
            modelState.AddModelError($"{prefix}.Value", "The rate can have at most three decimal places.");
        if (input.From is { } from && await db.EnteredRates.AnyAsync(r => r.AccountId == accountId && r.Utility == input.Utility
                && r.Kind == input.Kind && r.From == from && r.Id != id))
            modelState.AddModelError($"{prefix}.From", $"There's already an entered {input.Utility.ToString().ToLowerInvariant()} {Name(input.Kind)} from that date: edit that one instead.");
    }

    public static void Check(TariffInput input, ModelStateDictionary modelState, string prefix)
    {
        if (!TariffHistoryUtilities.Contains(input.Utility)) modelState.AddModelError(string.Empty, "Tariffs are only for electricity and gas.");
        if (input.StartsOn is { } starts && input.EndsOn is { } ends && ends < starts)
            modelState.AddModelError($"{prefix}.EndsOn", "It can't end before it starts.");
    }

    private static IReadOnlyCollection<UtilityType> TariffHistoryUtilities => Services.Bills.TariffHistory.Utilities;
}
