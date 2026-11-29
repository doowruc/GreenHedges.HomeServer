using GreenHedges.HomeServer.Utilities.Models;
using GreenHedges.HomeServer.Utilities.Services.Statements;

namespace GreenHedges.HomeServer.Utilities.Services.Bills;

/// <summary>
/// A month's costs for a utility, all including VAT. <see cref="Billed"/> and <see cref="Credits"/> are over the days
/// the statements bill its energy for; <see cref="Calculated"/> over the days the readings and rates give a figure for;
/// <see cref="Difference"/> over the days with both, so a month either side only partly covers isn't a false one.
/// </summary>
/// <param name="BilledDays">Days the statements bill energy for.</param>
/// <param name="CalculatedDays">Days the readings and the rates give a cost for.</param>
/// <param name="LikeDays">Days with both.</param>
/// <param name="Billed">What the statements charged for its billed days, credits apart; null with none.</param>
/// <param name="Credits">The statements' credits on those days (negative); null with none billed.</param>
/// <param name="Calculated">The readings × the rates for its calculated days; null with none.</param>
/// <param name="Difference">Billed less calculated over the like days, credits apart; null with none.</param>
/// <param name="Units">The kWh the readings give for its calculated days (gas: worked out from m³).</param>
public sealed record MonthCost(int Year, int Month, int DaysInMonth, int BilledDays, int CalculatedDays, int LikeDays,
    decimal? Billed, decimal? Credits, decimal? Calculated, decimal? Difference, decimal Units)
{
    public DateOnly First => new(Year, Month, 1);

    /// <summary>Whether billed and calculated both cover every day of it.</summary>
    public bool Whole => LikeDays == DaysInMonth;

    /// <summary>What was billed, less the credits; null with nothing billed.</summary>
    public decimal? BilledLessCredits => Billed is { } b ? b + (Credits ?? 0) : null;

    /// <summary>
    /// The month's cost a week, on average over the days it's for: billed (less credits) over its billed days; where
    /// nothing's billed yet, calculated over its calculated days (<see cref="PerWeekCalculated"/>).
    /// </summary>
    public decimal? PerWeek => BilledDays > 0 && BilledLessCredits is { } billed ? billed / BilledDays * 7
        : CalculatedDays > 0 && Calculated is { } calculated ? calculated / CalculatedDays * 7
        : null;

    /// <summary>Whether <see cref="PerWeek"/> is the calculated cost's, as nothing's billed.</summary>
    public bool PerWeekCalculated => BilledDays == 0 && CalculatedDays > 0;
}

/// <summary>The cost since the last statement: the readings × the rates, from the day after its last day of energy.</summary>
/// <param name="To">The last day the readings cover (the day before the latest reading).</param>
/// <param name="Cost">Including VAT; null if a day has no rate.</param>
/// <param name="NeedsRateFrom">The first day with no unit rate, standing charge or VAT rate: enter one.</param>
public sealed record SinceStatement(DateOnly From, DateOnly To, decimal? Cost, decimal Units, DateOnly? NeedsRateFrom)
{
    public int Days => To.DayNumber - From.DayNumber + 1;
}

/// <summary>A utility's costs: each month's (latest first), and since the last statement.</summary>
/// <param name="Since">Null without statements, or with no readings after the last one's energy.</param>
public sealed record UtilityCostsResult(UtilityType Utility, List<MonthCost> Months, SinceStatement? Since);

/// <summary>
/// Works out a utility's costs, never stored (see the design notes, "Costs"):
/// <list type="bullet">
/// <item><b>Billed:</b> each statement line spread evenly over its days (<see cref="ChargeDays"/>), so cancellations and
/// revisions land on the days they correct, with VAT at the fuel's rate for each day; credits kept apart.</item>
/// <item><b>Calculated:</b> each reading's units spread evenly over its days (from the reading before up to, not
/// including, its own: read to read, as the statements); each day costs its share × the unit rate that day, plus the
/// standing charge, plus VAT. Gas's m³ become kWh at the calorific value for the day (after the statements', the
/// latest). A day without a rate has no figure.</item>
/// </list>
/// Pure.
/// </summary>
public static class UtilityCosts
{
    public static UtilityCostsResult Work(UtilityType utility, IReadOnlyList<ReadingRow> readings, IEnumerable<StatementContents> statements,
        UtilityRates rates) => Work(utility, readings, statements, [rates]);

    /// <summary>
    /// A utility's costs from its rates: energy's one set, or water's for each service. A water day's units cost tap
    /// water's unit rate, plus waste water's on its share of them; both standing charges are added.
    /// </summary>
    public static UtilityCostsResult Work(UtilityType utility, IReadOnlyList<ReadingRow> readings, IEnumerable<StatementContents> statements,
        IReadOnlyList<UtilityRates> rates)
    {
        var billed = new Dictionary<DateOnly, (decimal Charges, decimal Credits)>();
        var energyDays = new HashSet<DateOnly>();
        var vat = Lookup(rates[0].Vat);
        foreach (var line in statements.SelectMany(s => s.Charges).Where(c => c.Utility == utility))
        {
            if (ChargeDays.Of(line) is not { } days) continue;
            var count = days.To.DayNumber - days.From.DayNumber + 1;
            for (var day = days.From; day <= days.To; day = day.AddDays(1))
            {
                var share = line.Amount / count * (1 + (vat(day) ?? 0) / 100);
                var (charges, credits) = billed.GetValueOrDefault(day);
                billed[day] = line.Kind == ChargeKind.Credit ? (charges, credits + share) : (charges + share, credits);
                if (line.Kind == ChargeKind.Usage) energyDays.Add(day);
            }
        }

        // Each service's unit rate on its share of the units (tap water's all of them, waste water's the share it's
        // charged on), and its standing charge: a day without any of them has no figure.
        var services = rates.Select(r => (
            UnitRate: Lookup(r.UnitRates),
            Standing: Lookup(r.StandingCharges),
            Share: r.Service == ChargeService.WasteWater ? Lookup(r.ReturnToSewer ?? [], carryOn: true) : (Func<DateOnly, decimal?>)(_ => 100m))).ToList();
        Func<DateOnly, decimal?> unitRate = day => services.Aggregate((decimal?)0m,
            (sum, s) => sum is { } t && s.UnitRate(day) is { } rate && s.Share(day) is { } share ? t + rate * share / 100 : null);
        Func<DateOnly, decimal?> standing = day => services.Aggregate((decimal?)0m,
            (sum, s) => sum is { } t && s.Standing(day) is { } perDay ? t + perDay : null);
        var calorific = Lookup(rates[0].CalorificValues, carryOn: true);
        var calculated = new Dictionary<DateOnly, (decimal? Cost, decimal Units)>();
        foreach (var row in readings)
        {
            if (row.Units is not { } units || row.Days is not { } days || days <= 0) continue;
            var perDay = units / days;
            for (var day = row.Date.AddDays(-days); day < row.Date; day = day.AddDays(1))
            {
                var kwh = utility == UtilityType.Gas
                    ? calorific(day) is { } cv ? perDay * GasConversion.VolumeCorrection * cv / GasConversion.KwhPerMegajoule : (decimal?)null
                    : perDay;
                decimal? cost = kwh is { } k && unitRate(day) is { } rate && standing(day) is { } perDayCharge && vat(day) is { } v
                    ? (k * rate + perDayCharge) / 100 * (1 + v / 100)
                    : null;
                calculated[day] = (cost, kwh ?? 0);
            }
        }

        var months = energyDays.Concat(calculated.Where(c => c.Value.Cost is not null).Select(c => c.Key))
            .Select(d => (d.Year, d.Month)).Distinct()
            .OrderByDescending(m => m)
            .Select(m => Month(m.Year, m.Month, billed, energyDays, calculated))
            .ToList();

        return new UtilityCostsResult(utility, months, Since(energyDays, readings, calculated, unitRate, standing, vat));
    }

    private static MonthCost Month(int year, int month, Dictionary<DateOnly, (decimal Charges, decimal Credits)> billed,
        HashSet<DateOnly> energyDays, Dictionary<DateOnly, (decimal? Cost, decimal Units)> calculated)
    {
        var days = Enumerable.Range(1, DateTime.DaysInMonth(year, month)).Select(d => new DateOnly(year, month, d)).ToList();
        var billedDays = days.Where(energyDays.Contains).ToList();
        var calculatedDays = days.Where(d => calculated.TryGetValue(d, out var c) && c.Cost is not null).ToList();
        var likeDays = billedDays.Intersect(calculatedDays).ToList();

        decimal Charges(IEnumerable<DateOnly> ds) => ds.Sum(d => billed.GetValueOrDefault(d).Charges);
        decimal Cost(IEnumerable<DateOnly> ds) => ds.Sum(d => calculated[d].Cost!.Value);

        return new MonthCost(year, month, days.Count, billedDays.Count, calculatedDays.Count, likeDays.Count,
            billedDays.Count > 0 ? Charges(billedDays) : null,
            billedDays.Count > 0 ? billedDays.Sum(d => billed.GetValueOrDefault(d).Credits) : null,
            calculatedDays.Count > 0 ? Cost(calculatedDays) : null,
            likeDays.Count > 0 ? Charges(likeDays) - Cost(likeDays) : null,
            calculatedDays.Sum(d => calculated[d].Units));
    }

    /// <summary>From the day after the statements' last day of energy up to the day before the latest reading.</summary>
    private static SinceStatement? Since(HashSet<DateOnly> energyDays, IReadOnlyList<ReadingRow> readings,
        Dictionary<DateOnly, (decimal? Cost, decimal Units)> calculated, Func<DateOnly, decimal?> unitRate, Func<DateOnly, decimal?> standing,
        Func<DateOnly, decimal?> vat)
    {
        if (energyDays.Count == 0 || readings.Count == 0) return null;
        var from = energyDays.Max().AddDays(1);
        var to = readings[^1].Date.AddDays(-1);
        if (to < from) return null;

        var days = Enumerable.Range(0, to.DayNumber - from.DayNumber + 1).Select(from.AddDays).ToList();
        var missing = days.FirstOrDefault(d => unitRate(d) is null || standing(d) is null || vat(d) is null);
        var complete = days.All(d => calculated.TryGetValue(d, out var c) && c.Cost is not null);
        return new SinceStatement(from, to,
            complete ? days.Sum(d => calculated[d].Cost!.Value) : null,
            days.Sum(d => calculated.TryGetValue(d, out var c) ? c.Units : 0),
            days.Any(d => unitRate(d) is null || standing(d) is null || vat(d) is null) ? missing : null);
    }

    /// <summary>
    /// The value in force on a day: the period covering it (an open-ended one carries on). With
    /// <paramref name="carryOn"/>, a day after the last period takes its value (calorific values after the statements').
    /// </summary>
    private static Func<DateOnly, decimal?> Lookup(List<RatePeriod> periods, bool carryOn = false)
    {
        var ordered = periods.OrderBy(p => p.From).ToList();
        return day =>
        {
            var p = ordered.LastOrDefault(p => p.From <= day);
            if (p is null) return null;
            return p.To is null || day <= p.To || (carryOn && p == ordered[^1]) ? p.Value : null;
        };
    }
}
