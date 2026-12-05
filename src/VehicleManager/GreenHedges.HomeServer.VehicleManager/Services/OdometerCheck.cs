namespace GreenHedges.HomeServer.VehicleManager.Services;

/// <summary>
/// Sanity checks on a fill-up's odometer reading, against the vehicle's other fill-ups. They only warn: the form asks
/// once before saving a reading that fails one (Save anyway), as it may be right (e.g. a replaced instrument cluster).
/// The fill-up form's script makes the same checks as you type; keep the two in step.
/// </summary>
public static class OdometerCheck
{
    /// <summary>
    /// How far trip miles and the odometer change may be apart before it warns. Real fill-ups have always been within
    /// 7 miles, nearly all within 1; a mistyped digit or a trip not reset is much more.
    /// </summary>
    public const int TripTolerance = 10;

    /// <summary>Another fill-up's odometer reading.</summary>
    public sealed record Reading(DateOnly Date, int Odometer);

    /// <param name="previous">The latest earlier fill-up with a reading.</param>
    /// <param name="next">The earliest later fill-up with a reading (adding or editing an older fill-up).</param>
    /// <param name="lastFull">
    /// The latest earlier full fill-up, if it has a reading: the trip is reset there (not at a partial fill-up), so the
    /// trip miles should match the odometer change since then.
    /// </param>
    public static List<string> Warnings(int? odometer, decimal? tripMiles, Reading? previous, Reading? next, Reading? lastFull)
    {
        var warnings = new List<string>();
        if (odometer is not { } odo) return warnings;

        if (previous is not null && odo < previous.Odometer)
            warnings.Add($"The odometer is lower than the previous fill-up's: {previous.Odometer:N0} miles on {previous.Date:dd/MM/yyyy}.");
        if (next is not null && odo > next.Odometer)
            warnings.Add($"The odometer is higher than the next fill-up's: {next.Odometer:N0} miles on {next.Date:dd/MM/yyyy}.");

        if (tripMiles is > 0 && lastFull is not null && odo >= lastFull.Odometer)
        {
            var change = odo - lastFull.Odometer;
            var gap = tripMiles.Value - change;
            if (Math.Abs(gap) > TripTolerance)
                warnings.Add($"Trip miles ({tripMiles:0.0}) are {Math.Abs(gap):0.0} miles {(gap > 0 ? "more" : "fewer")} than the odometer " +
                             $"change since the last full fill-up ({change:N0} miles from {lastFull.Odometer:N0} on {lastFull.Date:dd/MM/yyyy}).");
        }
        return warnings;
    }
}
