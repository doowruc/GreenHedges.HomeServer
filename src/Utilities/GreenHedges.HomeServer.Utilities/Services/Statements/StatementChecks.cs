using System.Globalization;
using GreenHedges.HomeServer.Utilities.Models;

namespace GreenHedges.HomeServer.Utilities.Services.Statements;

/// <summary>
/// The checks on a statement as read, whoever sent it. A problem stops it being imported: each fuel's lines must add up
/// to its total, to the penny, so a line missed or misread can't slip through. A warning is only shown: statements
/// print their quantities rounded, so a line's quantity × rate can be a penny or so off its amount. Pure.
/// </summary>
public static class StatementChecks
{
    /// <summary>A line's quantity × rate may be this far off its amount (pounds) before it's flagged: two years of statements are within 1.5p.</summary>
    public const decimal AmountTolerance = 0.02m;

    /// <summary>The calorific value worked out from a gas line's kWh may be this far off the printed one (a fraction) before it's flagged: they're within 0.25%.</summary>
    public const decimal CalorificValueTolerance = 0.005m;

    private static readonly CultureInfo EnGb = CultureInfo.GetCultureInfo("en-GB");

    public static (List<string> Problems, List<string> Warnings) Check(StatementContents statement)
    {
        var problems = new List<string>();
        var warnings = new List<string>();

        if (statement.FuelTotals.Count == 0) problems.Add("No total was found.");

        var utilities = statement.Charges.Where(c => c.Utility is not null).Select(c => c.Utility!.Value)
            .Concat(statement.FuelTotals.Keys).Distinct().Order();
        foreach (var utility in utilities)
        {
            var sum = statement.Charges.Where(c => c.Utility == utility).Sum(c => c.Amount);
            if (!statement.FuelTotals.TryGetValue(utility, out var total))
                problems.Add($"{utility} has lines but no total.");
            else if (sum != total)
                problems.Add($"{utility}'s lines add up to {Money(sum)}, but its total is {Money(total)}: a line wasn't read, or was misread.");
        }

        // Water: each service's lines add up to its subtotal too.
        foreach (var (service, subtotal) in statement.ServiceTotals ?? new Dictionary<ChargeService, decimal>())
        {
            var sum = statement.Charges.Where(c => c.Service == service).Sum(c => c.Amount);
            if (sum != subtotal)
                problems.Add($"{Name(service)}'s lines add up to {Money(sum)}, but its subtotal is {Money(subtotal)}: a line wasn't read, or was misread.");
        }

        // Water: waste water's usage is the stated share of tap water's, line by line.
        if (statement.ReturnToSewer is { } share)
            foreach (var waste in statement.Charges.Where(c => c is { Kind: ChargeKind.Usage, Service: ChargeService.WasteWater, Units: not null }))
            {
                var tap = statement.Charges.FirstOrDefault(c => c is { Kind: ChargeKind.Usage, Service: ChargeService.TapWater, Units: not null } && c.From == waste.From);
                var expected = tap?.Units * share / 100;
                if (expected is null || Math.Abs(waste.Units!.Value - expected.Value) > ShareTolerance)
                    warnings.Add($"Waste water's usage from {waste.From.ToString("d MMM yyyy", EnGb)}, {waste.Units} m³, isn't {share}% of tap water's" +
                                 (tap is null ? " (there's none for those dates)." : $" ({tap.Units} m³)."));
            }

        foreach (var charge in statement.Charges)
        {
            var what = $"{(charge.Service is { } s ? Name(s) : charge.Utility?.ToString() ?? "A")} line \"{charge.Description}\" from {charge.From.ToString("d MMM yyyy", EnGb)}";
            var unit = charge.Utility == UtilityType.Water ? "m³" : "kWh";
            if (charge.Kind == ChargeKind.Other)
                warnings.Add($"{what} isn't a kind of line this app knows; it's counted as it is.");
            if (charge.Kind == ChargeKind.Usage && (charge.Units is null || charge.UnitRate is null))
                warnings.Add($"{what} has no {unit} at a rate.");
            if (charge.Kind == ChargeKind.StandingCharge && (charge.Days is null || charge.StandingCharge is null))
                warnings.Add($"{what} has no days at a rate.");

            if (charge.Units is { } units && charge.UnitRate is { } unitRate)
                CheckAmount(what, $"{units} {unit} at {unitRate}p", units * unitRate / 100, charge.Amount);
            if (charge.Days is { } days && charge.StandingCharge is { } standing)
                CheckAmount(what, $"{days} days at {standing}p", days * standing / 100, charge.Amount);

            if (charge.CalorificValue is { } worked && charge.PrintedCalorificValue is > 0 and var printed
                && Math.Abs(worked - printed) / printed > CalorificValueTolerance)
                warnings.Add($"{what}: its kWh work out at a calorific value of {worked}, but {printed} is printed.");
        }

        return (problems, warnings);

        void CheckAmount(string what, string working, decimal expected, decimal amount)
        {
            if (Math.Abs(Math.Abs(amount) - expected) > AmountTolerance)
                warnings.Add($"{what}: {working} comes to {Money(expected)}, but it's {Money(Math.Abs(amount))}.");
        }
    }

    /// <summary>A waste water line's m³ may be this far off the share of tap water's: they're printed to 0.01 m³.</summary>
    public const decimal ShareTolerance = 0.01m;

    private static string Money(decimal amount) => amount.ToString("C", EnGb);

    public static string Name(ChargeService service) => service == ChargeService.TapWater ? "Tap water" : "Waste water";
}
