using Microsoft.EntityFrameworkCore;
using GreenHedges.HomeServer.VehicleManager.Data;
using GreenHedges.HomeServer.VehicleManager.ViewModels;

namespace GreenHedges.HomeServer.VehicleManager.Services;

/// <summary>
/// Partial fill-ups: the trip isn't reset at one, so the next full fill-up's trip miles run from the last full one,
/// and the fuel for them is its litres and those of the partial fill-ups between. Each vehicle's fill-ups go in date
/// order (then as added); partial fill-ups with no full one after them yet belong to no tank.
/// </summary>
public static class FuelTanks
{
    /// <summary>A fill-up, as far as tanks go.</summary>
    public sealed record Fill(int Id, int VehicleId, DateOnly Date, bool PartialFill, decimal Litres, decimal Cost);

    /// <summary>Each full fill-up after partial ones, by id: its tank. Full fill-ups with none before them aren't included.</summary>
    public static Dictionary<int, FuelTank> For(IEnumerable<Fill> fills)
    {
        var tanks = new Dictionary<int, FuelTank>();
        foreach (var vehicle in fills.GroupBy(f => f.VehicleId))
        {
            var partials = new List<Fill>();
            foreach (var fill in vehicle.OrderBy(f => f.Date).ThenBy(f => f.Id))
            {
                if (fill.PartialFill) { partials.Add(fill); continue; }
                if (partials.Count > 0)
                    tanks[fill.Id] = new FuelTank(fill.Litres + partials.Sum(p => p.Litres), fill.Cost + partials.Sum(p => p.Cost), partials.Count);
                partials.Clear();
            }
        }
        return tanks;
    }

    /// <summary>
    /// Sets <see cref="FuelEntryView.Tank"/> on <paramref name="entries"/> (of any of the current user's vehicles,
    /// filtered or not), from all their vehicles' fill-ups: the partial ones a full one closes may not be among them.
    /// </summary>
    public static async Task ApplyAsync(AppDbContext db, IReadOnlyCollection<FuelEntryView> entries)
    {
        var vehicleIds = entries.Select(e => e.VehicleId).Distinct().ToList();
        if (!await db.FuelEntries.AnyAsync(f => vehicleIds.Contains(f.VehicleId) && f.PartialFill)) return;

        var fills = (await db.FuelEntries.Where(f => vehicleIds.Contains(f.VehicleId))
                .Select(f => new { f.Id, f.VehicleId, f.Date, f.PartialFill, f.Litres, f.CostPerLitre, f.VoucherPerLitre }).ToListAsync())
            .Select(f => new Fill(f.Id, f.VehicleId, f.Date, f.PartialFill, f.Litres, FuelCalculations.TotalCost(f.Litres, f.CostPerLitre, f.VoucherPerLitre)));
        var tanks = For(fills);
        foreach (var entry in entries) entry.Tank = tanks.GetValueOrDefault(entry.Id);
    }
}
