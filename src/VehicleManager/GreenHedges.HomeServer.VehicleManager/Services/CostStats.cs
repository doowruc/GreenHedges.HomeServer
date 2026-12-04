namespace GreenHedges.HomeServer.VehicleManager.Services;

/// <summary>
/// Cost of ownership over time for the dashboard (from <see cref="CostOfOwnership.Costs"/>): by month or year,
/// vehicle and <see cref="CostGroup"/>, and year on year. Only what falls up to today counts, so a cost spread over a
/// year counts as the year goes. Pass "today" as <see cref="Reminders.UkToday"/>.
/// </summary>
public static class CostStats
{
    /// <summary>The 12 calendar months up to and including today's, oldest first ("Nov 25").</summary>
    public static CostBreakdown Monthly(IReadOnlyCollection<Cost> costs, IEnumerable<int> vehicleIds, DateOnly today)
    {
        var first = new DateOnly(today.Year, today.Month, 1).AddMonths(-11);
        return Breakdown(costs, vehicleIds, today, Enumerable.Range(0, 12)
            .Select(i => first.AddMonths(i))
            .Select(m => (m.ToString("MMM yy"), m, m.AddMonths(1).AddDays(-1))).ToList());
    }

    /// <summary>Every calendar year from the first cost's to today's, oldest first.</summary>
    public static CostBreakdown Yearly(IReadOnlyCollection<Cost> costs, IEnumerable<int> vehicleIds, DateOnly today) =>
        FirstYear(costs, today) is not { } firstYear ? new CostBreakdown([], [])
            : Breakdown(costs, vehicleIds, today, Enumerable.Range(firstYear, today.Year - firstYear + 1)
                .Select(y => (y.ToString(), new DateOnly(y, 1, 1), new DateOnly(y, 12, 31))).ToList());

    /// <summary>Every calendar year from the first cost's to today's, newest first, all vehicles together.</summary>
    public static List<YearCost> Years(IReadOnlyCollection<Cost> costs, DateOnly today)
    {
        if (FirstYear(costs, today) is not { } firstYear) return [];
        // AddYears keeps 29 February as 28 February.
        var sameDayLastYear = today.AddYears(-1);
        decimal Sum(CostGroup? group, DateOnly from, DateOnly to) =>
            costs.Where(c => group is null || c.Group == group).Sum(c => c.Between(from, to < today ? to : today));

        return Enumerable.Range(firstYear, today.Year - firstYear + 1).Reverse().Select(year =>
        {
            var current = year == today.Year;
            var (start, end) = (new DateOnly(year, 1, 1), new DateOnly(year, 12, 31));
            // The current year only runs to today, so compare it with last year up to the same day.
            var before = year == firstYear ? (decimal?)null
                : Sum(null, new DateOnly(year - 1, 1, 1), current ? sameDayLastYear : new DateOnly(year - 1, 12, 31));
            var total = Sum(null, start, end);

            var cumulative = Enumerable.Range(1, 12).Select(month =>
                current && month > today.Month ? (decimal?)null
                    : Math.Round(Sum(null, start, new DateOnly(year, month, 1).AddMonths(1).AddDays(-1)), 2)).ToList();

            return new YearCost(year,
                Math.Round(Sum(CostGroup.Fuel, start, end), 2),
                Math.Round(Sum(CostGroup.Maintenance, start, end), 2),
                Math.Round(Sum(CostGroup.Annual, start, end), 2),
                costs.Count(c => c.Group == CostGroup.Fuel && c.From.Year == year && c.From <= today),
                before is > 0 ? Math.Round((total - before.Value) / before.Value, 3) : null,
                current ? today : null,
                cumulative);
        }).ToList();
    }

    private static int? FirstYear(IReadOnlyCollection<Cost> costs, DateOnly today) =>
        costs.Where(c => c.From <= today).Select(c => (int?)c.From.Year).Min();

    /// <summary>Each vehicle's (in <paramref name="vehicleIds"/>' order) costs by group in each of the periods.</summary>
    private static CostBreakdown Breakdown(IReadOnlyCollection<Cost> costs, IEnumerable<int> vehicleIds, DateOnly today,
        List<(string Label, DateOnly From, DateOnly To)> periods)
    {
        var byVehicle = costs.ToLookup(c => c.VehicleId);
        List<decimal> Amounts(int vehicleId, CostGroup group) => periods
            .Select(p => Math.Round(byVehicle[vehicleId].Where(c => c.Group == group).Sum(c => c.Between(p.From, p.To < today ? p.To : today)), 2))
            .ToList();

        var series = vehicleIds
            .Select(id => new CostBreakdown.Series(id, Amounts(id, CostGroup.Fuel), Amounts(id, CostGroup.Maintenance), Amounts(id, CostGroup.Annual)))
            .Where(s => s.Total != 0)
            .ToList();
        return new CostBreakdown(periods.Select(p => p.Label).ToList(), series);
    }
}

/// <summary>
/// Costs per period (a month or a year, named by <see cref="Labels"/>), by vehicle and group: each of
/// <see cref="Vehicles"/> has one amount per label in each group. Vehicles with nothing in any period are left out.
/// </summary>
public sealed record CostBreakdown(List<string> Labels, List<CostBreakdown.Series> Vehicles)
{
    public sealed record Series(int VehicleId, List<decimal> Fuel, List<decimal> Maintenance, List<decimal> Annual)
    {
        public decimal Total => Fuel.Sum() + Maintenance.Sum() + Annual.Sum();
    }

    public decimal Total => Vehicles.Sum(v => v.Total);
}

/// <summary>
/// A calendar year's cost of ownership, all vehicles together, by group. <see cref="Cumulative"/> is the running total
/// at the end of each month, January to December; months still to come in the current year are null.
/// <see cref="Change"/> is the total's change from the year before (0.1 = 10% more), null for the first year or when
/// nothing was spent the year before. For the current year (<see cref="ToDate"/> set) both years are compared up to
/// the same day, so a part year isn't set against a whole one.
/// </summary>
public sealed record YearCost(int Year, decimal Fuel, decimal Maintenance, decimal Annual, int FillUps, decimal? Change,
    DateOnly? ToDate, List<decimal?> Cumulative)
{
    public decimal Total => Fuel + Maintenance + Annual;
}
