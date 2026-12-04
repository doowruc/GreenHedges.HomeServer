using GreenHedges.HomeServer.VehicleManager.Services;

namespace GreenHedges.HomeServer.VehicleManager.Tests.Unit;

public class CostPerMileTests
{
    private static readonly DateOnly Start = new(2026, 1, 1);
    private static readonly DateOnly Today = new(2026, 12, 31);

    private static Cost Fuel(DateOnly date, decimal amount) => new(1, CostGroup.Fuel, date, date, amount);

    /// <summary>10,000 miles on <see cref="Start"/>, then 10 miles a day for 100 days.</summary>
    private static readonly (DateOnly, int)[] Readings = [(Start, 10_000), (Start.AddDays(100), 11_000)];

    /// <summary>With fill-ups from the first reading to the last, unless <paramref name="fillUps"/> says otherwise.</summary>
    private static MileCost For(IEnumerable<Cost> costs, DateOnly from, DateOnly to, DateOnly? purchased = null, DateOnly? disposed = null,
        DateOnly? today = null, IEnumerable<(DateOnly, int)>? readings = null, (DateOnly, DateOnly)? fillUps = null, bool noFillUps = false) =>
        CostPerMile.For(costs, readings ?? Readings, noFillUps ? null : fillUps ?? (Start, Start.AddDays(100)), from, to, purchased, disposed, today ?? Today);

    [Fact]
    public void Costs_after_the_first_reading_up_to_the_last_over_the_miles_between()
    {
        // The first reading's fill-up is for miles before it; the last's for the miles up to it.
        var costs = new[] { Fuel(Start, 50), Fuel(Start.AddDays(50), 30), Fuel(Start.AddDays(100), 60), Fuel(Start.AddDays(101), 99),
            // £1 a day for a year from the first reading: 100 days of it.
            new Cost(1, CostGroup.Annual, Start, Start.AddDays(364), 365) };

        var result = For(costs, DateOnly.MinValue, DateOnly.MaxValue);

        Assert.Equal(new MileCost(190, 1_000), result);
        Assert.Equal(19.0m, result.PencePerMile);
    }

    [Fact]
    public void A_period_inside_the_readings_takes_the_mileage_between_them_by_days()
    {
        // Days 20 to 59: the odometer at the end of day 19 (10,190) to the end of day 59 (10,590).
        var result = For([Fuel(Start.AddDays(19), 99), Fuel(Start.AddDays(20), 10), Fuel(Start.AddDays(59), 30), Fuel(Start.AddDays(60), 99)],
            Start.AddDays(20), Start.AddDays(59));

        Assert.Equal(new MileCost(40, 400), result);
        Assert.Equal(10.0m, result.PencePerMile);
    }

    [Fact]
    public void Only_counts_while_the_vehicle_was_the_users_and_up_to_today()
    {
        var costs = new[] { new Cost(1, CostGroup.Annual, Start, Start.AddDays(99), 100) };

        // Bought on day 70: from the end of day 69.
        Assert.Equal(new MileCost(30, 310), For(costs, DateOnly.MinValue, DateOnly.MaxValue, purchased: Start.AddDays(70)));
        Assert.Equal(new MileCost(40, 400), For(costs, DateOnly.MinValue, DateOnly.MaxValue, disposed: Start.AddDays(40)));
        Assert.Equal(new MileCost(50, 500), For(costs, DateOnly.MinValue, DateOnly.MaxValue, today: Start.AddDays(50)));
    }

    [Fact]
    public void Only_counts_between_the_first_and_last_fill_ups()
    {
        // Readings from an MOT or service outside the fuel log would be miles with no fuel against them.
        var costs = new[] { new Cost(1, CostGroup.Annual, Start, Start.AddDays(99), 100) };

        Assert.Equal(new MileCost(50, 500), For(costs, DateOnly.MinValue, DateOnly.MaxValue, fillUps: (Start.AddDays(20), Start.AddDays(70))));
        Assert.Equal(MileCost.None, For(costs, DateOnly.MinValue, DateOnly.MaxValue, noFillUps: true));
    }

    [Fact]
    public void Several_readings_on_a_day_count_as_the_highest()
    {
        var result = For([Fuel(Start.AddDays(50), 20)], DateOnly.MinValue, DateOnly.MaxValue,
            readings: [(Start, 9_000), (Start, 10_000), (Start.AddDays(50), 10_400), (Start.AddDays(50), 10_500)]);

        Assert.Equal(new MileCost(20, 500), result);
    }

    [Fact]
    public void Nothing_without_enough_readings_days_or_miles()
    {
        Assert.Equal(MileCost.None, For([Fuel(Start, 10)], DateOnly.MinValue, DateOnly.MaxValue, readings: [(Start, 10_000)]));
        // Under 28 days of the period.
        Assert.Equal(MileCost.None, For([Fuel(Start.AddDays(90), 10)], Start.AddDays(74), DateOnly.MaxValue));
        // The period is outside the readings.
        Assert.Equal(MileCost.None, For([Fuel(Start.AddDays(200), 10)], Start.AddDays(150), Start.AddDays(250)));
        // The odometer didn't go up.
        Assert.Equal(MileCost.None, For([Fuel(Start.AddDays(40), 10)], DateOnly.MinValue, DateOnly.MaxValue,
            readings: [(Start, 10_000), (Start.AddDays(40), 10_000)]));
        Assert.Null(MileCost.None.PencePerMile);
    }

    [Fact]
    public void Vehicles_add_up_by_cost_and_miles()
    {
        // Not the average of 10p and 30p.
        var total = new MileCost(100, 1_000) + new MileCost(30, 100);
        Assert.Equal(new MileCost(130, 1_100), total);
        Assert.Equal(11.8m, total.PencePerMile);
    }
}
