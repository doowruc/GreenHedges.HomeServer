using GreenHedges.HomeServer.VehicleManager.Models;
using GreenHedges.HomeServer.VehicleManager.Services;
using GreenHedges.HomeServer.VehicleManager.ViewModels;
using static GreenHedges.HomeServer.VehicleManager.Services.CostOfOwnership;

namespace GreenHedges.HomeServer.VehicleManager.Tests.Unit;

public class CostStatsTests
{
    private static readonly DateOnly Today = new(2026, 10, 21);

    /// <summary>A fill-up costing £<paramref name="cost"/> (10 litres).</summary>
    private static FuelEntryView Fill(int vehicleId, DateOnly date, decimal cost, decimal? voucher = null) =>
        new() { VehicleId = vehicleId, Date = date, Litres = 10, CostPerLitre = cost / 10, VoucherPerLitre = voucher };

    private static ExpenseLineCost Line(int vehicleId, DateOnly date, ExpenseCategory category, decimal total, int? covers = null) =>
        new(vehicleId, date, category, total, covers);

    private static List<Cost> Costs(IEnumerable<FuelEntryView>? fills = null, IEnumerable<ExpenseLineCost>? lines = null, IEnumerable<InsurancePolicyView>? policies = null) =>
        CostOfOwnership.Costs(fills ?? [], lines ?? [], policies ?? []);

    [Theory]
    [InlineData(ExpenseCategory.Mot, CostGroup.Annual)]
    [InlineData(ExpenseCategory.Tax, CostGroup.Annual)]
    [InlineData(ExpenseCategory.BreakdownCover, CostGroup.Annual)]
    [InlineData(ExpenseCategory.Servicing, CostGroup.Maintenance)]
    [InlineData(ExpenseCategory.Repair, CostGroup.Maintenance)]
    [InlineData(ExpenseCategory.Tyres, CostGroup.Maintenance)]
    [InlineData(ExpenseCategory.Disposables, CostGroup.Maintenance)]
    [InlineData(ExpenseCategory.Other, CostGroup.Maintenance)]
    public void Each_category_counts_in_one_group(ExpenseCategory category, CostGroup group) => Assert.Equal(group, Cost.GroupFor(category));

    [Fact]
    public void Monthly_covers_the_12_months_up_to_this_one_by_vehicle_and_group()
    {
        var spend = CostStats.Monthly(Costs(
            [Fill(1, new(2025, 10, 31), 99), Fill(1, new(2025, 11, 1), 50), Fill(1, new(2025, 11, 20), 25), Fill(2, new(2026, 3, 5), 40),
             Fill(1, Today, 60), Fill(1, Today.AddDays(1), 99)],
            [Line(1, new(2026, 3, 9), ExpenseCategory.Repair, 120), Line(1, Today.AddDays(1), ExpenseCategory.Tyres, 99)]), [2, 1, 3], Today);

        Assert.Equal(12, spend.Labels.Count);
        Assert.Equal(("Nov 25", "Oct 26"), (spend.Labels[0], spend.Labels[^1]));
        // In the order given; vehicle 3 has nothing.
        Assert.Equal([2, 1], spend.Vehicles.Select(v => v.VehicleId));
        Assert.Equal([75m, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 60m], spend.Vehicles[1].Fuel);
        Assert.Equal([0m, 0, 0, 0, 120m, 0, 0, 0, 0, 0, 0, 0], spend.Vehicles[1].Maintenance);
        Assert.Equal(40m, spend.Vehicles[0].Fuel[4]);
        Assert.Equal(295m, spend.Total);
    }

    [Fact]
    public void Fuel_is_after_vouchers()
    {
        // £1.50 a litre less 5p voucher, 10 litres.
        Assert.Equal(14.50m, CostStats.Monthly(Costs([Fill(1, Today, 15, voucher: 0.05m)]), [1], Today).Total);
    }

    [Fact]
    public void Annual_costs_are_spread_over_a_year_from_the_invoice_and_count_only_up_to_today()
    {
        // £365 for the MOT on 1 Jan 2026 (a non-leap year): £1 a day, 31 in January, 294 days to today.
        var spend = CostStats.Monthly(Costs(lines: [Line(1, new(2026, 1, 1), ExpenseCategory.Mot, 365)]), [1], Today);
        var annual = spend.Vehicles.Single().Annual;
        Assert.Equal([0m, 0, 31, 28, 31, 30, 31, 30, 31, 31, 30, 21], annual);
        Assert.Equal(294m, annual.Sum());
    }

    [Fact]
    public void A_tax_line_is_spread_over_the_months_it_covers()
    {
        var spend = CostStats.Monthly(Costs(lines: [
            Line(1, new(2026, 9, 1), ExpenseCategory.Tax, 15, covers: 1),     // all of it in September
            Line(1, new(2026, 3, 1), ExpenseCategory.Tax, 184, covers: 6)     // 184 days: £1 a day, March to August
        ]), [1], Today);
        Assert.Equal([0m, 0, 0, 0, 31, 30, 31, 30, 31, 31, 15, 0], spend.Vehicles.Single().Annual);
    }

    [Fact]
    public void Insurance_is_each_vehicles_share_spread_over_its_time_on_the_policy()
    {
        // £730 for two cars for the year from 1 Jan 2025 00:00 to 31 Dec 2025 23:59: £365 each, £1 a day.
        var policy = new InsurancePolicyView
        {
            Premium = 730,
            Vehicles =
            [
                new() { VehicleId = 1, From = new(2025, 1, 1, 0, 0, 0), To = new(2025, 12, 31, 23, 59, 0) },
                new() { VehicleId = 2, From = new(2025, 1, 1, 0, 0, 0), To = new(2025, 12, 31, 23, 59, 0) }
            ]
        };
        var spend = CostStats.Monthly(Costs(policies: [policy]), [1, 2], Today);
        Assert.Equal([30m, 31, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], spend.Vehicles[0].Annual);   // November and December 2025
        var years = CostStats.Years(Costs(policies: [policy]), Today);
        Assert.Equal((730m, 0m, 0m), (years.Single(y => y.Year == 2025).Annual, years[0].Fuel, years[0].Annual));
    }

    [Fact]
    public void Yearly_runs_from_the_first_cost_to_this_year_including_empty_years()
    {
        var spend = CostStats.Yearly(Costs([Fill(1, new(2023, 6, 1), 30), Fill(1, new(2023, 7, 1), 20), Fill(1, new(2026, 1, 1), 10)],
            [Line(1, new(2024, 2, 2), ExpenseCategory.Disposables, 8)]), [1], Today);

        Assert.Equal(["2023", "2024", "2025", "2026"], spend.Labels);
        Assert.Equal([50m, 0, 0, 10m], spend.Vehicles.Single().Fuel);
        Assert.Equal([0m, 8m, 0, 0], spend.Vehicles.Single().Maintenance);
    }

    [Fact]
    public void Nothing_gives_nothing()
    {
        Assert.Empty(CostStats.Yearly([], [1], Today).Labels);
        Assert.Empty(CostStats.Years([], Today));
        Assert.Empty(CostStats.Monthly([], [1], Today).Vehicles);
    }

    [Fact]
    public void Years_have_each_group_and_running_totals_by_month_newest_first()
    {
        var years = CostStats.Years(Costs(
            [Fill(1, new(2025, 1, 10), 40), Fill(2, new(2025, 3, 10), 60), Fill(1, new(2025, 12, 31), 100), Fill(1, new(2026, 2, 1), 30)],
            [Line(1, new(2025, 3, 1), ExpenseCategory.Servicing, 150)]), Today);

        Assert.Equal([2026, 2025], years.Select(y => y.Year));
        Assert.Equal([40m, 40, 250, 250, 250, 250, 250, 250, 250, 250, 250, 350], years[1].Cumulative);
        Assert.Equal((200m, 150m, 0m, 350m, 3), (years[1].Fuel, years[1].Maintenance, years[1].Annual, years[1].Total, years[1].FillUps));
        // This year stops at this month.
        Assert.Equal([0m, 30, 30, 30, 30, 30, 30, 30, 30, 30, null, null], years[0].Cumulative);
    }

    [Fact]
    public void Change_is_against_the_year_before_and_this_year_against_last_year_to_the_same_day()
    {
        var years = CostStats.Years(Costs([
            Fill(1, new(2024, 5, 1), 100),
            Fill(1, new(2025, 5, 1), 150),
            Fill(1, new(2025, 10, 22), 500),  // after today's date last year, so not compared
            Fill(1, new(2026, 5, 1), 120)
        ]), Today);

        var (now, last, first) = (years[0], years[1], years[2]);
        Assert.Equal((-0.2m, Today), (now.Change, now.ToDate));
        Assert.Equal((5.5m, (DateOnly?)null), (last.Change, last.ToDate));
        Assert.Null(first.Change);
    }

    [Fact]
    public void No_change_after_a_year_with_nothing_spent()
    {
        var years = CostStats.Years(Costs([Fill(1, new(2024, 5, 1), 100), Fill(1, new(2026, 5, 1), 50)]), Today);
        // 2026 after an empty 2025; 2025 is all down on 2024.
        Assert.Equal([null, -1m, null], years.Select(y => y.Change));
    }
}
