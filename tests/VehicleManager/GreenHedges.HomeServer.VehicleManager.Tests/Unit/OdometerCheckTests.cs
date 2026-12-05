using GreenHedges.HomeServer.VehicleManager.Services;

namespace GreenHedges.HomeServer.VehicleManager.Tests.Unit;

public class OdometerCheckTests
{
    private static readonly OdometerCheck.Reading Previous = new(new DateOnly(2026, 1, 1), 10_000);
    private static readonly OdometerCheck.Reading Next = new(new DateOnly(2026, 2, 1), 10_800);

    [Fact]
    public void A_reading_in_step_with_the_others_and_the_trip_is_fine()
    {
        Assert.Empty(OdometerCheck.Warnings(10_400, 405.5m, Previous, Next, Previous));
        Assert.Empty(OdometerCheck.Warnings(10_000, null, Previous, Next, Previous));   // the same as the previous: fine
        Assert.Empty(OdometerCheck.Warnings(null, 400, Previous, Next, Previous));      // no reading: nothing to check
        Assert.Empty(OdometerCheck.Warnings(10_400, 400, null, null, null));            // the first fill-up
    }

    [Fact]
    public void A_reading_lower_than_the_previous_fill_ups_warns()
    {
        Assert.Equal(["The odometer is lower than the previous fill-up's: 10,000 miles on 01/01/2026."],
            OdometerCheck.Warnings(9_999, null, Previous, Next, Previous));
    }

    [Fact]
    public void A_reading_higher_than_the_next_fill_ups_warns()
    {
        Assert.Equal(["The odometer is higher than the next fill-up's: 10,800 miles on 01/02/2026."],
            OdometerCheck.Warnings(10_801, null, Previous, Next, Previous));
    }

    [Theory]
    [InlineData(410, null)]     // exactly the tolerance: fine
    [InlineData(390, null)]
    [InlineData(410.1, "Trip miles (410.1) are 10.1 miles more than the odometer change since the last full fill-up (400 miles from 10,000 on 01/01/2026).")]
    [InlineData(40, "Trip miles (40.0) are 360.0 miles fewer than the odometer change since the last full fill-up (400 miles from 10,000 on 01/01/2026).")]
    public void Trip_miles_far_from_the_odometer_change_since_the_last_full_fill_up_warn(double trip, string? warning)
    {
        Assert.Equal(warning is null ? [] : [warning], OdometerCheck.Warnings(10_400, (decimal)trip, Previous, null, Previous));
    }

    [Fact]
    public void After_partial_fill_ups_the_trip_is_compared_from_the_last_full_one()
    {
        // The partial fill-up at 10,200 isn't where the trip was reset; the full one at 10,000 is.
        var partial = new OdometerCheck.Reading(new DateOnly(2026, 1, 10), 10_200);
        Assert.Empty(OdometerCheck.Warnings(10_400, 400, partial, null, Previous));
    }

    [Fact]
    public void Without_a_reading_at_the_last_full_fill_up_the_trip_is_not_checked()
    {
        Assert.Empty(OdometerCheck.Warnings(10_400, 40, Previous, null, lastFull: null));
    }

    [Fact]
    public void A_reading_lower_than_the_last_full_fill_ups_warns_once_not_about_the_trip_too()
    {
        Assert.Single(OdometerCheck.Warnings(9_000, 400, Previous, null, Previous));
    }
}
