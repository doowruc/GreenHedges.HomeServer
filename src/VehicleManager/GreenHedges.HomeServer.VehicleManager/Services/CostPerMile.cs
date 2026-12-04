namespace GreenHedges.HomeServer.VehicleManager.Services;

/// <summary>
/// A vehicle's cost of ownership per mile over a period: its costs (<see cref="CostOfOwnership.Costs"/>) over the
/// miles its odometer readings say it covered. A reading is the odometer at the end of its day, and the mileage
/// between readings goes up in proportion to the days. Only the part of the period between the first and last
/// readings counts (nothing is guessed beyond them), and between the first and last fill-ups (miles outside the fuel
/// log would have no fuel against them), while the vehicle was the user's and up to today. The costs are counted over
/// just that part: the days after the reading it starts from, up to and including the one it ends at (so a fill-up
/// counts towards the miles before it, the fuel it puts back).
/// </summary>
public static class CostPerMile
{
    /// <param name="costs">The vehicle's costs.</param>
    /// <param name="readings">Its odometer readings, in miles (a previous owner's too: they only place the mileage).</param>
    /// <param name="fillUps">The dates of its first and last fill-ups; null without any.</param>
    /// <returns><see cref="MileCost.None"/> when the readings and fill-ups cover under <see cref="MileageTrend.MinDays"/> days of the period, or no miles.</returns>
    public static MileCost For(IEnumerable<Cost> costs, IEnumerable<(DateOnly Date, int Odometer)> readings,
        (DateOnly First, DateOnly Last)? fillUps, DateOnly from, DateOnly to, DateOnly? purchased, DateOnly? disposed, DateOnly today)
    {
        if (fillUps is not { } fuel) return MileCost.None;
        // The highest reading of each day, oldest first.
        var odometer = readings.GroupBy(r => r.Date).Select(g => (Date: g.Key, Odometer: g.Max(r => r.Odometer)))
            .OrderBy(r => r.Date).ToList();
        if (odometer.Count < 2) return MileCost.None;

        // It starts from the odometer at the end of the day before the period (or the purchase), or of the first fill-up.
        var start = Latest(odometer[0].Date, fuel.First, purchased?.AddDays(-1), from == DateOnly.MinValue ? null : from.AddDays(-1));
        var end = Earliest(to, odometer[^1].Date, fuel.Last, disposed, today);
        if (end.DayNumber - start.DayNumber < MileageTrend.MinDays) return MileCost.None;

        var miles = At(odometer, end) - At(odometer, start);
        if (miles <= 0) return MileCost.None;
        return new(Math.Round(costs.Sum(c => c.Between(start.AddDays(1), end)), 2), miles);
    }

    /// <summary>The odometer on <paramref name="date"/>, which is within the readings.</summary>
    private static int At(List<(DateOnly Date, int Odometer)> odometer, DateOnly date)
    {
        var before = odometer.Last(r => r.Date <= date);
        if (before.Date == date) return before.Odometer;
        var after = odometer.First(r => r.Date > date);
        var share = (double)(date.DayNumber - before.Date.DayNumber) / (after.Date.DayNumber - before.Date.DayNumber);
        return (int)Math.Round(before.Odometer + share * (after.Odometer - before.Odometer), MidpointRounding.AwayFromZero);
    }

    private static DateOnly Latest(DateOnly date, params DateOnly?[] others) =>
        others.Aggregate(date, (max, d) => d is { } x && x > max ? x : max);

    private static DateOnly Earliest(DateOnly date, params DateOnly?[] others) =>
        others.Aggregate(date, (min, d) => d is { } x && x < min ? x : min);
}
