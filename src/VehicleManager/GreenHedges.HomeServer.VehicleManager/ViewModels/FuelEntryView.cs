using System.Linq.Expressions;
using GreenHedges.HomeServer.VehicleManager.Models;
using GreenHedges.HomeServer.VehicleManager.Services;

namespace GreenHedges.HomeServer.VehicleManager.ViewModels;

/// <summary>A fill-up for display, with the figures calculated from its raw data.</summary>
public class FuelEntryView
{
    public int Id { get; init; }
    public int VehicleId { get; init; }
    public string VehicleName { get; init; } = string.Empty;
    /// <summary>The vehicle's fuel type, i.e. what this fill-up bought.</summary>
    public FuelType FuelType { get; init; }
    public DateOnly Date { get; init; }
    public List<FuelStopView> Stops { get; init; } = [];
    public decimal Litres { get; init; }
    public decimal CostPerLitre { get; init; }
    public decimal? VoucherPerLitre { get; init; }

    /// <summary>Not filled to full: it has no MPG or pence per mile of its own (see <see cref="Tank"/>).</summary>
    public bool PartialFill { get; init; }

    /// <summary>
    /// For a full fill-up after partial ones: the litres and cost of it and them together, which its trip miles cover
    /// (set by <see cref="FuelTanks.ApplyAsync"/>); null otherwise, when its own litres and cost are the tank's.
    /// </summary>
    public FuelTank? Tank { get; set; }
    public decimal? TripAverageMpg { get; init; }
    public decimal? TripMiles { get; init; }
    public int? Range { get; init; }
    public int? Odometer { get; init; }

    public static readonly Expression<Func<FuelEntry, FuelEntryView>> Projection = f => new FuelEntryView
    {
        Id = f.Id,
        VehicleId = f.VehicleId,
        VehicleName = f.Vehicle!.Make + " " + f.Vehicle.Model,
        FuelType = f.Vehicle.FuelType,
        Date = f.Date,
        Stops = f.Stops.OrderBy(s => s.Sequence)
            .Select(s => new FuelStopView(s.FuelStation!.FuelBrandId, s.FuelStation.FuelBrand!.Name, s.FuelStationId, s.FuelStation.Name))
            .ToList(),
        Litres = f.Litres,
        CostPerLitre = f.CostPerLitre,
        VoucherPerLitre = f.VoucherPerLitre,
        PartialFill = f.PartialFill,
        TripAverageMpg = f.TripAverageMpg,
        TripMiles = f.TripMiles,
        Range = f.Range,
        Odometer = f.Odometer
    };

    /// <summary>The brand, or brands joined with " + " for a split fill-up.</summary>
    public string Brand => Join(s => s.Brand);

    /// <summary>The station, or stations joined with " + " for a split fill-up (same order as <see cref="Brand"/>).</summary>
    public string Station => Join(s => s.Station);

    /// <summary>Brand and station together, e.g. "Shell Meadowbank"; "BP Oak Lane + Shell Meadowbank" for a split fill-up.</summary>
    public string FuelStation => Join(s => $"{s.Brand} {s.Station}");

    private string Join(Func<FuelStopView, string> name) => string.Join(" + ", Stops.Select(name));

    // --- Calculated values ---

    public decimal EffectiveCostPerLitre => FuelCalculations.EffectiveCostPerLitre(CostPerLitre, VoucherPerLitre);

    public decimal TotalCost => FuelCalculations.TotalCost(Litres, CostPerLitre, VoucherPerLitre);

    public decimal Gallons => Litres / FuelCalculations.LitresPerGallon;

    /// <summary>The litres put back in for its trip miles: its own, or with the partial fill-ups before it (<see cref="Tank"/>).</summary>
    public decimal TankLitres => Tank?.Litres ?? Litres;

    /// <summary>What those litres cost.</summary>
    public decimal TankCost => Tank?.Cost ?? TotalCost;

    /// <summary>Real MPG: trip miles since the last full fill divided by gallons put back in since; none for a partial fill.</summary>
    public decimal? CalculatedMpg =>
        !PartialFill && TripMiles is > 0 && TankLitres > 0 ? Math.Round(TripMiles.Value / (TankLitres / FuelCalculations.LitresPerGallon), 1) : null;

    /// <summary>How far the trip computer's MPG is from reality (positive = optimistic dash).</summary>
    public decimal? MpgDifference =>
        CalculatedMpg is { } calc && TripAverageMpg is { } dash ? dash - calc : null;

    public decimal? CostPerMile =>
        !PartialFill && TripMiles is > 0 ? Math.Round(TankCost / TripMiles.Value, 3) : null;
}
