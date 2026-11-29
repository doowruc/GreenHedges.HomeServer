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

        if (statement.FuelTotals.Count == 0) problems.Add("No gas or electricity total was found.");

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

        foreach (var charge in statement.Charges)
        {
            var what = $"{charge.Utility?.ToString() ?? "A"} line \"{charge.Description}\" from {charge.From.ToString("d MMM yyyy", EnGb)}";
            if (charge.Kind == ChargeKind.Other)
                warnings.Add($"{what} isn't a kind of line this app knows; it's counted as it is.");
            if (charge.Kind == ChargeKind.Energy && (charge.Kwh is null || charge.UnitRate is null))
                warnings.Add($"{what} has no kWh at a rate.");
            if (charge.Kind == ChargeKind.StandingCharge && (charge.Days is null || charge.StandingCharge is null))
                warnings.Add($"{what} has no days at a rate.");

            if (charge.Kwh is { } kwh && charge.UnitRate is { } unitRate)
                CheckAmount(what, $"{kwh} kWh at {unitRate}p", kwh * unitRate / 100, charge.Amount);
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

    private static string Money(decimal amount) => amount.ToString("C", EnGb);
}
