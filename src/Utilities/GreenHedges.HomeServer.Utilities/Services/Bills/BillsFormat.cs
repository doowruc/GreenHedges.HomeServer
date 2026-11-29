using System.Globalization;
using System.Linq.Expressions;
using GreenHedges.HomeServer.Utilities.Models;
using GreenHedges.HomeServer.Utilities.Services.Statements;

namespace GreenHedges.HomeServer.Utilities.Services.Bills;

/// <summary>How bills are shown: suppliers' names, money, dates and what a statement line was for. en-GB throughout.</summary>
public static class BillsFormat
{
    private static readonly CultureInfo EnGb = CultureInfo.GetCultureInfo("en-GB");

    public static string Name(this Supplier supplier) => supplier switch
    {
        Supplier.BritishGas => "British Gas",
        Supplier.SouthEastWater => "South East Water",
        _ => supplier.ToString()
    };

    /// <summary>£1,234.56; a credit as −£3.60.</summary>
    public static string Money(decimal amount) =>
        amount < 0 ? "−" + (-amount).ToString("C", EnGb) : amount.ToString("C", EnGb);

    public static string Date(DateOnly date) => date.ToString("d MMM yyyy", EnGb);

    /// <summary>"5 Mar 2030 to 4 Apr 2030", or one date.</summary>
    public static string Dates(DateOnly from, DateOnly to) => from == to ? Date(from) : $"{Date(from)} to {Date(to)}";

    private static string Number(decimal value) => value.ToString("#,##0.###", EnGb);

    /// <summary>What a line's amount is made of: "415.2 kWh at 4.321p", "30 days at 25.123p", gas's m³ and calorific value.</summary>
    public static IEnumerable<string> Workings(StatementCharge line)
    {
        if (line.Units is { } units && line.UnitRate is { } rate)
            yield return $"{Number(units)} {(line.Utility == UtilityType.Water ? "m³" : "kWh")} at {Number(rate)}p";
        if (line.Days is { } days && line.StandingCharge is { } standing) yield return $"{days} {(days == 1 ? "day" : "days")} at {Number(standing)}p";
        if (line.GasUnits is { } gasUnits && line.PrintedCalorificValue is { } printed)
            yield return $"{Number(gasUnits)} m³ at a calorific value of {Number(printed)}" +
                         (line.CalorificValue is { } used ? $" ({Number(used)} used)" : "");
    }

    /// <summary>"1,000 (actual, 5 Mar 2030) to 1,037.1 (estimated, 4 Apr 2030)", or null without reads.</summary>
    public static string? Reads(StatementCharge line)
    {
        static string? Read(MeterRead? read) =>
            read is null ? null : $"{Number(read.Value)} ({read.Kind.ToString().ToLowerInvariant()}, {Date(read.Date)})";

        var reads = new[] { Read(line.StartRead), Read(line.EndRead) }.OfType<string>().ToList();
        return reads.Count == 0 ? null : string.Join(" to ", reads);
    }

    /// <summary>A stored line projected as it was read, for the pages (which never use the entity).</summary>
    public static readonly Expression<Func<StatementLine, StatementCharge>> AsCharge = l => new StatementCharge(
        l.Utility, l.Kind, l.Description, l.From, l.To, l.Amount,
        l.Units, l.UnitRate, l.Days, l.StandingCharge, l.GasUnits, l.PrintedCalorificValue,
        l.StartRead != null && l.StartReadOn != null && l.StartReadKind != null
            ? new MeterRead(l.StartRead.Value, l.StartReadOn.Value, l.StartReadKind.Value) : null,
        l.EndRead != null && l.EndReadOn != null && l.EndReadKind != null
            ? new MeterRead(l.EndRead.Value, l.EndReadOn.Value, l.EndReadKind.Value) : null,
        l.Service);

    public static string Plural(int count, string one, string many) => $"{count} {(count == 1 ? one : many)}";
}
