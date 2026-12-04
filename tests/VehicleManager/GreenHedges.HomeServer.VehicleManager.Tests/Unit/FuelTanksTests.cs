using GreenHedges.HomeServer.VehicleManager.Services;

namespace GreenHedges.HomeServer.VehicleManager.Tests.Unit;

public class FuelTanksTests
{
    private static FuelTanks.Fill Fill(int id, int day, bool partial, decimal litres, int vehicle = 1) =>
        new(id, vehicle, new DateOnly(2026, 1, day), partial, litres, litres * 1.5m);

    [Fact]
    public void A_full_fill_up_gathers_the_partial_ones_since_the_last_full_one()
    {
        var tanks = FuelTanks.For([Fill(1, 1, false, 40), Fill(2, 5, true, 10), Fill(3, 7, true, 5), Fill(4, 9, false, 25)]);

        Assert.Equal(new FuelTank(40, 60, 2), Assert.Single(tanks, t => t.Key == 4).Value);
        Assert.Single(tanks);   // full fill-ups with nothing before them have no tank
    }

    [Fact]
    public void Fill_ups_go_in_date_order_then_as_added()
    {
        // Added out of order: the partial one (id 3) is dated before the full one (id 2).
        var tanks = FuelTanks.For([Fill(1, 1, false, 40), Fill(2, 9, false, 30), Fill(3, 5, true, 10), Fill(4, 9, true, 8), Fill(5, 9, false, 20)]);

        Assert.Equal(new FuelTank(40, 60, 1), tanks[2]);
        Assert.Equal(new FuelTank(28, 42, 1), tanks[5]);
    }

    [Fact]
    public void Each_vehicle_has_its_own_tanks()
    {
        var tanks = FuelTanks.For([Fill(1, 1, true, 10, vehicle: 1), Fill(2, 2, false, 30, vehicle: 2), Fill(3, 3, false, 30, vehicle: 1)]);

        Assert.Equal([3], tanks.Keys);
        Assert.Equal(new FuelTank(40, 60, 1), tanks[3]);
    }

    [Fact]
    public void The_latest_partial_fill_ups_belong_to_no_tank_yet()
    {
        Assert.Empty(FuelTanks.For([Fill(1, 1, false, 40), Fill(2, 5, true, 10)]));
    }
}
