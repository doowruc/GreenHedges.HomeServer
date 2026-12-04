using GreenHedges.HomeServer.VehicleManager.Services;
using GreenHedges.HomeServer.VehicleManager.ViewModels;

namespace GreenHedges.HomeServer.VehicleManager.Tests.Unit;

public class FuelStatsServiceTests
{
    private static FuelEntryView Fill(int day, decimal litres, decimal? miles, int? odometer = null) =>
        new() { Date = new DateOnly(2026, 1, day), Litres = litres, CostPerLitre = 1.5m, TripMiles = miles, Odometer = odometer };

    [Fact]
    public void Average_mpg_is_weighted_by_fuel_not_an_average_of_averages()
    {
        // 45.5 and 22.7 MPG tanks: average of averages would be 34.1; weighted is 500 miles / 13.2 gallons.
        var summary = new FuelStatsService().Summarise([Fill(1, 40, 400), Fill(2, 20, 100)]);
        Assert.Equal(37.9m, summary.AverageMpg);
        Assert.Equal(500m, summary.TotalMiles);
        Assert.Equal(90.00m, summary.TotalCost);
    }

    [Fact]
    public void Fill_ups_without_miles_count_towards_cost_but_not_mpg()
    {
        var summary = new FuelStatsService().Summarise([Fill(1, 40, 400), Fill(2, 30, null)]);
        Assert.Equal(45.5m, summary.AverageMpg);
        Assert.Equal(70m, summary.TotalLitres);
        Assert.Equal(2, summary.FillUps);
    }

    [Fact]
    public void From_date_limits_the_period()
    {
        var summary = new FuelStatsService().Summarise([Fill(1, 40, 400, 1000), Fill(10, 20, 100, 1100)], from: new DateOnly(2026, 1, 5));
        Assert.Equal(1, summary.FillUps);
        Assert.Equal(1100, summary.LatestOdometer);
    }

    [Fact]
    public void A_full_fill_up_after_partial_ones_counts_their_fuel_and_the_latest_partial_ones_wait()
    {
        // Full 40 l / 400 mi, then 10 l partial and 30 l full over 400 mi (the trip runs on), then a 15 l partial.
        var entries = new[] { Fill(1, 40, 400), Fill(2, 10, 150), Fill(3, 30, 400), Fill(4, 15, 100) };
        entries[1] = new FuelEntryView { Date = entries[1].Date, Litres = 10, CostPerLitre = 1.5m, TripMiles = 150, PartialFill = true };
        entries[3] = new FuelEntryView { Date = entries[3].Date, Litres = 15, CostPerLitre = 1.5m, TripMiles = 100, PartialFill = true };
        entries[2].Tank = new FuelTank(40, 60, 1);

        var summary = new FuelStatsService().Summarise(entries);

        Assert.Equal(800m, summary.TotalMiles);                                  // not the partial ones' trip miles
        Assert.Equal(Math.Round(800 / (80 / FuelCalculations.LitresPerGallon), 1), summary.AverageMpg); // 45.5, not the 15 l
        Assert.Equal(Math.Round(120m / 800, 3), summary.CostPerMile);
        Assert.Equal(95m, summary.TotalLitres);                                  // spending and litres: every fill-up
        Assert.Equal(4, summary.FillUps);
    }

    [Fact]
    public void No_fill_ups_is_empty()
    {
        Assert.Equal(FuelSummary.Empty, new FuelStatsService().Summarise([]));
    }
}
