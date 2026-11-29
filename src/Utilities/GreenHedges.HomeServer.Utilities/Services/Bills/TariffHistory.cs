using GreenHedges.HomeServer.Utilities.Models;
using GreenHedges.HomeServer.Utilities.Services.Statements;

namespace GreenHedges.HomeServer.Utilities.Services.Bills;

/// <summary>A rate entered by hand, as the working-out needs it.</summary>
public sealed record EnteredRateInfo(int Id, UtilityType Utility, RateKind Kind, DateOnly From, decimal Value);

/// <summary>A tariff entered by hand.</summary>
public sealed record EnteredTariffInfo(int Id, UtilityType Utility, string Name, DateOnly StartsOn, DateOnly? EndsOn, decimal? ExitFee);

/// <summary>A value in force over a run of days (both ends included), and where it comes from.</summary>
/// <param name="To">The last day; null for one still in force: the latest VAT rate, or an entered rate.</param>
/// <param name="FirstStatement">The date of the first statement giving it for these days; null for an entered rate.</param>
/// <param name="LastStatement">The last.</param>
/// <param name="EnteredId">The entered rate it comes from; null for statements.</param>
public sealed record RatePeriod(DateOnly From, DateOnly? To, decimal Value, DateOnly? FirstStatement, DateOnly? LastStatement, int? EnteredId = null)
{
    public bool Entered => EnteredId is not null;
}

/// <summary>Two statements giving different values for the same days: the later one's is used.</summary>
public sealed record RateConflict(string What, DateOnly From, DateOnly To, decimal Earlier, decimal Later, DateOnly EarlierStatement, DateOnly LaterStatement);

/// <summary>Days with no value.</summary>
/// <param name="SinceStatements">After the last statement (up to today): a rate to enter. Otherwise between statements: usually one not imported.</param>
public sealed record RateGap(string What, DateOnly From, DateOnly To, bool SinceStatements);

/// <summary>Days an entered rate gives a different value from a statement's: the statement's is used.</summary>
public sealed record RateDifference(DateOnly From, DateOnly To, decimal Entered, decimal Statement);

/// <summary>How an entered rate is used: on how many days (those no statement covers), and where statements differ.</summary>
public sealed record EnteredRateUse(EnteredRateInfo Rate, int DaysUsed, List<RateDifference> Differences);

/// <summary>A tariff as the statements name it: which statements' periods, as its start isn't printed.</summary>
/// <param name="CoveredFrom">The start of the first statement period that names it.</param>
/// <param name="CoveredTo">The end of the last.</param>
public sealed record TariffSeen(string Name, DateOnly? Ends, decimal? ExitFee, DateOnly CoveredFrom, DateOnly CoveredTo, int Statements);

/// <summary>A utility's rates over time: the statements', and entered ones for the days they don't cover.</summary>
/// <param name="UnitRates">Each run of days with one unit rate, from statements or entered.</param>
/// <param name="CoveredFrom">The first day any statement gives it a unit rate or standing charge; null with none.</param>
/// <param name="CoveredTo">The last.</param>
/// <param name="Gaps">Runs of days with no unit rate, or no standing charge (each kind on its own, as energy runs to the
/// day before a read and a standing charge includes it), from the first day with one up to today.</param>
public sealed record UtilityRates(
    UtilityType Utility,
    List<RatePeriod> UnitRates,
    List<RatePeriod> StandingCharges,
    List<RatePeriod> Vat,
    List<RatePeriod> CalorificValues,
    List<TariffSeen> Tariffs,
    List<EnteredTariffInfo> EnteredTariffs,
    List<EnteredRateUse> EnteredRates,
    List<RateConflict> Conflicts,
    List<RateGap> Gaps,
    DateOnly? CoveredFrom,
    DateOnly? CoveredTo);

/// <summary>
/// Works out each utility's rates over time from its statements' lines and the rates entered by hand, never stored.
/// The rules (see the design notes, "Tariffs"):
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
/// <item><b>Entered rates</b> fill the days no statement gives a value for, from their date until the next entered one
/// of their kind, up to today: where a statement covers a day, its rate is used, and a different entered one is
/// reported. VAT carries on past the statements until an entered VAT rate later than their last setting.</item>
/// <item><b>Tariffs</b> are as the headers name them, with the statement periods that do: their start isn't printed;
/// and as entered.</item>
/// </list>
/// Pure.
/// </summary>
public static class TariffHistory
{
    /// <summary>The utilities statements are read for: the ones billed in energy.</summary>
    public static readonly UtilityType[] Utilities = [UtilityType.Electricity, UtilityType.Gas];

    public static List<UtilityRates> Work(IEnumerable<StatementContents> statements, DateOnly today,
        IEnumerable<EnteredRateInfo>? enteredRates = null, IEnumerable<EnteredTariffInfo>? enteredTariffs = null)
    {
        var ordered = statements.OrderBy(s => s.StatementDate).ThenBy(s => s.CoveringTo).ToList();
        var rates = (enteredRates ?? []).ToList();
        var tariffs = (enteredTariffs ?? []).ToList();
        return Utilities.Select(u => Work(u, ordered, today,
            rates.Where(r => r.Utility == u).ToList(), tariffs.Where(t => t.Utility == u).OrderBy(t => t.StartsOn).ToList())).ToList();
    }

    private static UtilityRates Work(UtilityType utility, List<StatementContents> statements, DateOnly today,
        List<EnteredRateInfo> entered, List<EnteredTariffInfo> enteredTariffs)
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

        var uses = new List<EnteredRateUse>();
        var unitRates = Combine(unit, Of(entered, RateKind.UnitRate), today, uses);
        var standingCharges = Combine(standing, Of(entered, RateKind.StandingCharge), today, uses);
        var vat = Combine(VatDays(utility, statements, Of(entered, RateKind.Vat), today), Of(entered, RateKind.Vat), today, uses, openEnded: true);

        var gaps = Gaps(unitRates, "Unit rate", unit.LastDay, today).Concat(Gaps(standingCharges, "Standing charge", standing.LastDay, today))
            .OrderBy(g => g.From).ToList();

        var tariffs = statements
            .SelectMany(s => s.Tariffs.Where(t => t.Utility == utility).Select(t => (Statement: s, Tariff: t)))
            .GroupBy(x => x.Tariff.Name)
            .Select(g => new TariffSeen(g.Key, g.Last().Tariff.Ends, g.Last().Tariff.ExitFee,
                g.Min(x => x.Statement.CoveringFrom), g.Max(x => x.Statement.CoveringTo), g.Count()))
            .OrderBy(t => t.CoveredFrom)
            .ToList();

        return new UtilityRates(utility, unitRates, standingCharges, vat, calorific.Periods(),
            tariffs, enteredTariffs, uses.OrderBy(u => u.Rate.Kind).ThenBy(u => u.Rate.From).ToList(), conflicts, gaps, first, last);
    }

    private static List<EnteredRateInfo> Of(List<EnteredRateInfo> entered, RateKind kind) =>
        entered.Where(r => r.Kind == kind).OrderBy(r => r.From).ToList();

    /// <summary>
    /// The statements' values, and for the days they don't give one, the latest entered rate from on or before the day
    /// (from the first day either has one up to today). Notes how each entered rate is used.
    /// </summary>
    private static List<RatePeriod> Combine(DayMap statements, List<EnteredRateInfo> entered, DateOnly today, List<EnteredRateUse> uses,
        bool openEnded = false)
    {
        var days = new SortedDictionary<DateOnly, (decimal Value, DateOnly? Statement, int? EnteredId)>();
        foreach (var (day, value, statement) in statements.Values) days[day] = (value, statement, null);

        if (entered.Count > 0)
        {
            var start = statements.FirstDay is { } f && f < entered[0].From ? f : entered[0].From;
            // Up to today, or the last statement or entered rate if later: an entered rate is in force from its own date on.
            var end = new[] { statements.LastDay ?? today, today, entered[^1].From }.Max();
            for (var day = start; day <= end; day = day.AddDays(1))
                if (!days.ContainsKey(day) && entered.LastOrDefault(r => r.From <= day) is { } rate)
                    days[day] = (rate.Value, null, rate.Id);

            for (var i = 0; i < entered.Count; i++)
            {
                var rate = entered[i];
                var spanTo = i + 1 < entered.Count ? entered[i + 1].From.AddDays(-1) : end;
                var differences = Runs(Days(rate.From, spanTo)
                        .Where(d => statements.Value(d) is { } v && v != rate.Value)
                        .Select(d => (Day: d, Statement: statements.Value(d)!.Value)))
                    .Select(r => new RateDifference(r.From, r.To, rate.Value, r.Key))
                    .ToList();
                uses.Add(new EnteredRateUse(rate, days.Values.Count(v => v.EnteredId == rate.Id), differences));
            }
        }

        var periods = new List<RatePeriod>();
        foreach (var (day, (value, statement, enteredId)) in days)
            if (periods.Count > 0 && periods[^1] is { To: { } to } p && to.AddDays(1) == day && p.Value == value && p.EnteredId == enteredId)
                periods[^1] = p with
                {
                    To = day,
                    FirstStatement = Earlier(p.FirstStatement, statement),
                    LastStatement = Later(p.LastStatement, statement)
                };
            else
                periods.Add(new RatePeriod(day, day, value, statement, statement, enteredId));

        // Still in force: an entered rate carries on, and so does VAT.
        if (periods.Count > 0 && (openEnded || periods[^1].Entered)) periods[^1] = periods[^1] with { To = null };
        return periods;
    }

    /// <summary>
    /// The days the statements give a fuel's VAT rate: from their first setting to the end of the last statement, and on
    /// past it up to today, unless an entered VAT rate is later than their last setting.
    /// </summary>
    private static DayMap VatDays(UtilityType utility, List<StatementContents> statements, List<EnteredRateInfo> entered, DateOnly today)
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

        var map = new DayMap("VAT", null);
        if (settings.Count == 0) return map;
        var lastSetting = settings.Keys.Last();
        var covered = statements.Max(s => s.CoveringTo);
        var end = covered > today ? covered : today;
        var points = settings.ToList();
        for (var day = settings.Keys.First(); day <= end; day = day.AddDays(1))
        {
            if (day > covered && entered.LastOrDefault(r => r.From <= day) is { } rate && rate.From > lastSetting) continue;
            var (on, (value, statement)) = points.Last(p => p.Key <= day);
            map.Set((day, day), value, statement);
        }
        return map;
    }

    /// <summary>Runs of days with no value, from the first day with one up to today (or the last, if later).</summary>
    private static IEnumerable<RateGap> Gaps(List<RatePeriod> periods, string what, DateOnly? lastStatementDay, DateOnly today)
    {
        if (periods.Count == 0) return [];
        var withValue = new HashSet<DateOnly>();
        foreach (var p in periods)
            for (var d = p.From; d <= (p.To ?? today); d = d.AddDays(1)) withValue.Add(d);
        var end = withValue.Max() > today ? withValue.Max() : today;
        return Runs(Days(periods[0].From, end).Where(d => !withValue.Contains(d)).Select(d => (Day: d, Key: 0)))
            .Select(r => new RateGap(what, r.From, r.To, lastStatementDay is not { } l || r.From > l));
    }

    /// <summary>An energy line's days (<see cref="ChargeDays"/>).</summary>
    private static (DateOnly From, DateOnly To) ReadToRead(StatementCharge line) => ChargeDays.ReadToRead(line.From, line.To);

    private static DateOnly? Later(DateOnly? a, DateOnly? b) => a is null ? b : b is null ? a : a > b ? a : b;

    private static DateOnly? Earlier(DateOnly? a, DateOnly? b) => a is null ? b : b is null ? a : a < b ? a : b;

    private static IEnumerable<DateOnly> Days(DateOnly from, DateOnly to)
    {
        for (var d = from; d <= to; d = d.AddDays(1)) yield return d;
    }

    /// <summary>Consecutive days with the same key as runs.</summary>
    private static List<(DateOnly From, DateOnly To, TKey Key)> Runs<TKey>(IEnumerable<(DateOnly Day, TKey Key)> days)
    {
        var runs = new List<(DateOnly From, DateOnly To, TKey Key)>();
        foreach (var (day, key) in days.OrderBy(d => d.Day))
            if (runs.Count > 0 && runs[^1].To.AddDays(1) == day && EqualityComparer<TKey>.Default.Equals(runs[^1].Key, key))
                runs[^1] = (runs[^1].From, day, key);
            else runs.Add((day, day, key));
        return runs;
    }

    /// <summary>A value for each day, set statement by statement (later wins), reporting where a value changes (if given a list to).</summary>
    private sealed class DayMap(string what, List<RateConflict>? conflicts)
    {
        private readonly SortedDictionary<DateOnly, (decimal Value, DateOnly Statement)> _days = [];

        public IEnumerable<DateOnly> Days => _days.Keys;

        public IEnumerable<(DateOnly Day, decimal Value, DateOnly Statement)> Values => _days.Select(d => (d.Key, d.Value.Value, d.Value.Statement));

        public DateOnly? FirstDay => _days.Count > 0 ? _days.Keys.First() : null;

        public DateOnly? LastDay => _days.Count > 0 ? _days.Keys.Last() : null;

        public decimal? Value(DateOnly day) => _days.TryGetValue(day, out var v) ? v.Value : null;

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

        /// <summary>Runs of consecutive days with the same value, whichever statements give it (calorific values, which aren't entered).</summary>
        public List<RatePeriod> Periods()
        {
            var periods = new List<RatePeriod>();
            foreach (var (day, (value, statement)) in _days)
                if (periods.Count > 0 && periods[^1] is { To: { } to } p && to.AddDays(1) == day && p.Value == value)
                    periods[^1] = p with { To = day, FirstStatement = Earlier(p.FirstStatement, statement), LastStatement = Later(p.LastStatement, statement) };
                else
                    periods.Add(new RatePeriod(day, day, value, statement, statement));
            return periods;
        }
    }
}
