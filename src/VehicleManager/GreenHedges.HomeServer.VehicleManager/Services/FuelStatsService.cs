using GreenHedges.HomeServer.VehicleManager.ViewModels;

namespace GreenHedges.HomeServer.VehicleManager.Services;

public class FuelStatsService
{
    /// <summary>
    /// Summarises a set of fill-ups (with their tanks set by <see cref="FuelTanks.ApplyAsync"/>). MPG is weighted
    /// (total miles / total gallons) over full fill-ups that have trip miles recorded, rather than an average of
    /// averages: each with the litres it and the partial fill-ups before it put back (its tank), so the latest partial
    /// fill-ups count only once a full one follows. Spending and litres are every fill-up's.
    /// </summary>
    public FuelSummary Summarise(IEnumerable<FuelEntryView> source, DateOnly? from = null)
    {
        var entries = source.Where(e => from is null || e.Date >= from).ToList();
        if (entries.Count == 0) return FuelSummary.Empty;

        var totalLitres = entries.Sum(e => e.Litres);
        var totalCost = entries.Sum(e => e.TotalCost);

        var withMiles = entries.Where(e => !e.PartialFill && e.TripMiles is > 0).ToList();
        decimal? totalMiles = withMiles.Count > 0 ? withMiles.Sum(e => e.TripMiles!.Value) : null;
        decimal? avgMpg = null, costPerMile = null;
        if (totalMiles is > 0)
        {
            var gallons = withMiles.Sum(e => e.TankLitres) / FuelCalculations.LitresPerGallon;
            avgMpg = gallons > 0 ? Math.Round(totalMiles.Value / gallons, 1) : null;
            costPerMile = Math.Round(withMiles.Sum(e => e.TankCost) / totalMiles.Value, 3);
        }

        var dash = entries.Where(e => !e.PartialFill && e.TripAverageMpg is > 0).Select(e => e.TripAverageMpg!.Value).ToList();

        return new FuelSummary(
            FillUps: entries.Count,
            TotalLitres: totalLitres,
            TotalCost: totalCost,
            TotalMiles: totalMiles,
            AverageMpg: avgMpg,
            AverageTripComputerMpg: dash.Count > 0 ? Math.Round(dash.Average(), 1) : null,
            AverageCostPerLitre: totalLitres > 0 ? Math.Round(totalCost / totalLitres, 3) : null,
            CostPerMile: costPerMile,
            LatestOdometer: entries.Where(e => e.Odometer.HasValue).Select(e => e.Odometer).Max(),
            FirstFillUp: entries.Min(e => e.Date),
            LastFillUp: entries.Max(e => e.Date));
    }
}
