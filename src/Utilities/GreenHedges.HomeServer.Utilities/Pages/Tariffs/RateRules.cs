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
    /// <summary>The supplier whose account a utility's rates belong to.</summary>
    public static Supplier SupplierOf(UtilityType utility) => utility == UtilityType.Water ? Supplier.SouthEastWater : Supplier.BritishGas;

    /// <summary>The account a utility's rates are entered for: its supplier's, made by the first import of one of its statements.</summary>
    public static Task<int?> AccountIdAsync(AppDbContext db, UtilityType utility)
    {
        var supplier = SupplierOf(utility);
        return db.Accounts.Where(a => a.Supplier == supplier).Select(a => (int?)a.Id).FirstOrDefaultAsync();
    }

    /// <summary>The kinds of rate a utility has: water has no VAT.</summary>
    public static RateKind[] KindsOf(UtilityType utility) =>
        utility == UtilityType.Water ? [RateKind.UnitRate, RateKind.StandingCharge] : Enum.GetValues<RateKind>();

    /// <summary>The highest a kind of rate can be, and how it's shown: a water standing charge is pounds a year.</summary>
    public static (decimal Max, string Unit) Limits(RateKind kind, UtilityType utility = UtilityType.Electricity) => kind switch
    {
        RateKind.Vat => (100m, "%"),
        RateKind.UnitRate => (1_000m, utility == UtilityType.Water ? "p per m³" : "p per kWh"),
        _ => utility == UtilityType.Water ? (1_000m, "£ a year") : (1_000m, "p per day")
    };

    public static string Name(RateKind kind) => kind switch
    {
        RateKind.UnitRate => "unit rate",
        RateKind.StandingCharge => "standing charge",
        _ => "VAT rate"
    };

    /// <summary>"water tap water unit rate", "gas standing charge".</summary>
    public static string Describe(UtilityType utility, ChargeService? service, RateKind kind) =>
        $"{utility.ToString().ToLowerInvariant()}{(service is { } s ? $" {StatementChecks.Name(s).ToLowerInvariant()}" : "")} {Name(kind)}";

    /// <summary>A value as entered: "4.5p", "5%", or a water standing charge's "£60.00 a year".</summary>
    public static string Show(UtilityType utility, RateKind kind, decimal value) => kind switch
    {
        RateKind.Vat => $"{value:0.###}%",
        RateKind.StandingCharge when utility == UtilityType.Water => $"{Services.Bills.BillsFormat.Money(value)} a year",
        _ => $"{value:0.###}p"
    };

    /// <summary>
    /// A rate for a utility (and, for water, a service) that has that kind of rate, in its range, and the only one of its
    /// kind for its utility and service from its date.
    /// </summary>
    public static async Task CheckAsync(AppDbContext db, int accountId, RateInput input, int? id, ModelStateDictionary modelState, string prefix)
    {
        if (!TariffHistoryUtilities.Contains(input.Utility))
            modelState.AddModelError(string.Empty, "Rates are only for electricity, gas and water.");
        else if (input.Utility == UtilityType.Water ? input.Service is null : input.Service is not null)
            modelState.AddModelError(string.Empty, input.Utility == UtilityType.Water
                ? "A water rate is for tap water or waste water." : "Only water's rates are for a service.");
        if (!KindsOf(input.Utility).Contains(input.Kind))
            modelState.AddModelError($"{prefix}.Kind", "Water has no VAT.");
        var (max, unit) = Limits(input.Kind, input.Utility);
        if (input.Value is < 0 || input.Value > max)
            modelState.AddModelError($"{prefix}.Value", $"The {Name(input.Kind)} must be between 0 and {max:#,0} {unit}.");
        if (input.Value is { } v && Math.Round(v, 3) != v)
            modelState.AddModelError($"{prefix}.Value", "The rate can have at most three decimal places.");
        if (input.From is { } from && await db.EnteredRates.AnyAsync(r => r.AccountId == accountId && r.Utility == input.Utility
                && r.Service == input.Service && r.Kind == input.Kind && r.From == from && r.Id != id))
            modelState.AddModelError($"{prefix}.From", $"There's already an entered {Describe(input.Utility, input.Service, input.Kind)} from that date: edit that one instead.");
    }

    public static void Check(TariffInput input, ModelStateDictionary modelState, string prefix)
    {
        if (!TariffHistoryUtilities.Contains(input.Utility)) modelState.AddModelError(string.Empty, "Tariffs are only for electricity, gas and water.");
        if (input.StartsOn is { } starts && input.EndsOn is { } ends && ends < starts)
            modelState.AddModelError($"{prefix}.EndsOn", "It can't end before it starts.");
    }

    private static IReadOnlyCollection<UtilityType> TariffHistoryUtilities => Services.Bills.TariffHistory.Utilities;
}
