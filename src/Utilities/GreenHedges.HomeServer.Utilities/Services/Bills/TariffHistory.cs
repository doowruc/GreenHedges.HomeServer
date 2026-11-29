using GreenHedges.HomeServer.Utilities.Models;
using GreenHedges.HomeServer.Utilities.Services.Statements;

namespace GreenHedges.HomeServer.Utilities.Services.Bills;

/// <summary>A value in force over a run of days (both ends included), and the statements it comes from.</summary>
/// <param name="To">The last day; null for a VAT rate still in force (the latest).</param>
/// <param name="FirstStatement">The date of the first statement giving it for these days.</param>
/// <param name="LastStatement">The last.</param>
public sealed record RatePeriod(DateOnly From, DateOnly? To, decimal Value, DateOnly FirstStatement, DateOnly LastStatement);

/// <summary>Two statements giving different values for the same days: the later one's is used.</summary>
public sealed record RateConflict(string What, DateOnly From, DateOnly To, decimal Earlier, decimal Later, DateOnly EarlierStatement, DateOnly LaterStatement);

/// <summary>Days with no value, between the first and last days that have one.</summary>
public sealed record RateGap(string What, DateOnly From, DateOnly To);

/// <summary>A tariff as the statements name it: which statements' periods, as its start isn't printed.</summary>
/// <param name="CoveredFrom">The start of the first statement period that names it.</param>
/// <param name="CoveredTo">The end of the last.</param>
public sealed record TariffSeen(string Name, DateOnly? Ends, decimal? ExitFee, DateOnly CoveredFrom, DateOnly CoveredTo, int Statements);

/// <summary>A utility's rates over time, as its statements give them.</summary>
/// <param name="CoveredFrom">The first day any statement gives it a unit rate or standing charge; null with none.</param>
/// <param name="CoveredTo">The last.</param>
/// <param name="Gaps">Runs of days with no unit rate, or no standing charge, between the first and last days with one
/// (each kind on its own, as energy runs to the day before a read and a standing charge includes it): usually a
/// statement that hasn't been imported.</param>
public sealed record UtilityRates(
    UtilityType Utility,
    List<RatePeriod> UnitRates,
    List<RatePeriod> StandingCharges,
    List<RatePeriod> Vat,
    List<RatePeriod> CalorificValues,
    List<TariffSeen> Tariffs,
    List<RateConflict> Conflicts,
    List<RateGap> Gaps,
    DateOnly? CoveredFrom,
    DateOnly? CoveredTo);

/// <summary>
/// Works out each utility's rates over time from its statements' lines, never stored. The rules (see the design notes,
/// "Tariffs"):
/// <list type="bullet">
/// <item>A <b>unit rate</b> is each energy line's, over its days read to read (its last date belongs to the next line);
/// a <b>standing charge</b> each standing charge line's, over its days counting both ends; a gas line's
/// <b>calorific value</b> is the one its kWh were worked out with, over its days read to read. Cancellations repeat
/// earlier charges, so they're left out.</item>
/// <item>Where statements overlap (a re-issued one), the <b>later statement wins</b>. A different unit rate or standing
/// charge is reported as a conflict; a different calorific value isn't, as an estimate replaced by a read gives
/// another one.</item>
/// <item><b>VAT</b> per fuel: a statement with one VAT rate sets it for both fuels from the start of its period; a "VAT
/// rate changed" line sets one fuel's from its date; a statement with several rates and no such line sets nothing (the
/// rate before carries on). A rate runs until the next.</item>
/// <item><b>Tariffs</b> are as the headers name them, with the statement periods that do: their start isn't printed.</item>
/// </list>
/// Pure.
/// </summary>
public static class TariffHistory
{
    /// <summary>The utilities statements are read for: the ones billed in energy.</summary>
    public static readonly UtilityType[] Utilities = [UtilityType.Electricity, UtilityType.Gas];

    public static List<UtilityRates> Work(IEnumerable<StatementContents> statements)
    {
        var ordered = statements.OrderBy(s => s.StatementDate).ThenBy(s => s.CoveringTo).ToList();
        return Utilities.Select(u => Work(u, ordered)).ToList();
    }

    private static UtilityRates Work(UtilityType utility, List<StatementContents> statements)
    {
        var conflicts = new List<RateConflict>();
        var unit = new DayMap("Unit rate", conflicts);
        var standing = new DayMap("Standing charge", conflicts);
        var calorific = new DayMap("Calorific value", null);

        foreach (var statement in statements)
            foreach (var line in statement.Charges.Where(c => c.Utility == utility))
            {
                if (line.Kind == ChargeKind.Energy && line.UnitRate is { } rate)
                {
                    unit.Set(ReadToRead(line), rate, statement.StatementDate);
                    if (line.CalorificValue is { } cv) calorific.Set(ReadToRead(line), cv, statement.StatementDate);
                }
                else if (line.Kind == ChargeKind.StandingCharge && line.StandingCharge is { } perDay)
                    standing.Set((line.From, line.To), perDay, statement.StatementDate);
            }

        var covered = unit.Days.Concat(standing.Days).ToList();
        DateOnly? first = covered.Count > 0 ? covered.Min() : null, last = covered.Count > 0 ? covered.Max() : null;
        var gaps = Gaps(unit, "Unit rate").Concat(Gaps(standing, "Standing charge")).OrderBy(g => g.From).ToList();

        var tariffs = statements
            .SelectMany(s => s.Tariffs.Where(t => t.Utility == utility).Select(t => (Statement: s, Tariff: t)))
            .GroupBy(x => x.Tariff.Name)
            .Select(g => new TariffSeen(g.Key, g.Last().Tariff.Ends, g.Last().Tariff.ExitFee,
                g.Min(x => x.Statement.CoveringFrom), g.Max(x => x.Statement.CoveringTo), g.Count()))
            .OrderBy(t => t.CoveredFrom)
            .ToList();

        return new UtilityRates(utility, unit.Periods(), standing.Periods(), Vat(utility, statements), calorific.Periods(),
            tariffs, conflicts, gaps, first, last);
    }

    /// <summary>Runs of days a map has no value for, between its first and last.</summary>
    private static IEnumerable<RateGap> Gaps(DayMap map, string what)
    {
        var days = map.Days.ToList();
        return days.Count == 0 ? [] : Runs(Days(days[0], days[^1]).Where(d => !map.Has(d))).Select(r => new RateGap(what, r.From, r.To));
    }

    /// <summary>An energy line's days: from its first read up to, not including, the day of its last.</summary>
    private static (DateOnly From, DateOnly To) ReadToRead(StatementCharge line) => (line.From, line.To > line.From ? line.To.AddDays(-1) : line.From);

    private static List<RatePeriod> Vat(UtilityType utility, List<StatementContents> statements)
    {
        // Where each statement sets the rate, in statement order: a later statement's setting for a date wins.
        var settings = new SortedDictionary<DateOnly, (decimal Rate, DateOnly Statement)>();
        foreach (var statement in statements)
        {
            var rates = statement.Vat.Select(v => v.Rate).Distinct().ToList();
            if (rates.Count == 1) settings[statement.CoveringFrom] = (rates[0], statement.StatementDate);
            foreach (var change in statement.VatChanges.Where(c => c.Utility == utility))
                settings[change.On] = (change.Rate, statement.StatementDate);
        }

        // A rate runs until the next different one.
        var periods = new List<RatePeriod>();
        foreach (var (on, (rate, statementDate)) in settings)
        {
            if (periods.Count > 0 && periods[^1].Value == rate)
            {
                periods[^1] = periods[^1] with { LastStatement = Later(periods[^1].LastStatement, statementDate) };
                continue;
            }
            if (periods.Count > 0) periods[^1] = periods[^1] with { To = on.AddDays(-1) };
            periods.Add(new RatePeriod(on, null, rate, statementDate, statementDate));
        }
        return periods;
    }

    private static DateOnly Later(DateOnly a, DateOnly b) => a > b ? a : b;

    private static IEnumerable<DateOnly> Days(DateOnly from, DateOnly to)
    {
        for (var d = from; d <= to; d = d.AddDays(1)) yield return d;
    }

    /// <summary>Consecutive days as runs.</summary>
    private static List<(DateOnly From, DateOnly To)> Runs(IEnumerable<DateOnly> days)
    {
        var runs = new List<(DateOnly From, DateOnly To)>();
        foreach (var day in days.Order())
            if (runs.Count > 0 && runs[^1].To.AddDays(1) == day) runs[^1] = (runs[^1].From, day);
            else runs.Add((day, day));
        return runs;
    }

    /// <summary>A value for each day, set statement by statement (later wins), reporting where a value changes (if given a list to).</summary>
    private sealed class DayMap(string what, List<RateConflict>? conflicts)
    {
        private readonly SortedDictionary<DateOnly, (decimal Value, DateOnly Statement)> _days = [];

        public IEnumerable<DateOnly> Days => _days.Keys;

        public bool Has(DateOnly day) => _days.ContainsKey(day);

        public void Set((DateOnly From, DateOnly To) days, decimal value, DateOnly statement)
        {
            for (var day = days.From; day <= days.To; day = day.AddDays(1))
            {
                if (conflicts is not null && _days.TryGetValue(day, out var before) && before.Value != value)
                {
                    // Runs of days with the same two values and statements are one conflict.
                    if (conflicts.Count > 0 && conflicts[^1] is var c && c.What == what && c.To.AddDays(1) == day
                        && c.Earlier == before.Value && c.Later == value && c.EarlierStatement == before.Statement && c.LaterStatement == statement)
                        conflicts[^1] = c with { To = day };
                    else
                        conflicts.Add(new RateConflict(what, day, day, before.Value, value, before.Statement, statement));
                }
                _days[day] = (value, statement);
            }
        }

        /// <summary>Runs of consecutive days with the same value, whichever statements give it.</summary>
        public List<RatePeriod> Periods()
        {
            var periods = new List<RatePeriod>();
            foreach (var (day, (value, statement)) in _days)
                if (periods.Count > 0 && periods[^1] is { To: { } to } p && to.AddDays(1) == day && p.Value == value)
                    periods[^1] = p with
                    {
                        To = day,
                        FirstStatement = statement < p.FirstStatement ? statement : p.FirstStatement,
                        LastStatement = Later(p.LastStatement, statement)
                    };
                else
                    periods.Add(new RatePeriod(day, day, value, statement, statement));
            return periods;
        }
    }
}
