using System.Text.Json;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using GreenHedges.HomeServer.VehicleManager.Data;
using GreenHedges.HomeServer.VehicleManager.Services;
using GreenHedges.HomeServer.VehicleManager.ViewModels;

namespace GreenHedges.HomeServer.VehicleManager.Pages;

public class IndexModel(AppDbContext db, FuelStatsService stats) : PageModel
{
    public record VehicleCard(VehicleView Vehicle, FuelSummary AllTime, FuelSummary Year, FuelEntryView? Last, List<DueDateView> DueDates,
        Ownership OwnershipAllTime, Ownership OwnershipYear);

    /// <summary>A vehicle's cost of ownership over a period up to today, and per mile over the part its odometer readings cover.</summary>
    public record Ownership(decimal Cost, MileCost PerMile);

    public List<VehicleCard> Cards { get; private set; } = [];

    /// <summary>Due dates within <see cref="Reminders.SoonDays"/> days, or overdue, for every vehicle, soonest first.</summary>
    public List<DueDateView> ComingUp { get; private set; } = [];

    /// <summary>
    /// Cost of ownership charts (wwwroot/js/spend-chart.js): the last 12 months by month, and all time by year, each
    /// by vehicle and group (fuel, maintenance, annual).
    /// </summary>
    public string? MonthlySpendJson { get; private set; }
    public string? YearlySpendJson { get; private set; }

    /// <summary>The vehicles with costs, for the charts' vehicle choice: id and name.</summary>
    public List<(int Id, string Name)> SpendVehicles { get; private set; } = [];

    /// <summary>Each year's cost of ownership, newest first: the year-on-year chart (<see cref="YearOnYearJson"/>) and table.</summary>
    public List<YearCost> Years { get; private set; } = [];
    public string? YearOnYearJson { get; private set; }

    /// <summary>Each of <see cref="Years"/>' pence per mile, all vehicles together (null without the readings for it).</summary>
    public Dictionary<int, decimal?> YearPencePerMile { get; private set; } = [];

    public async Task OnGetAsync()
    {
        var vehicles = await db.Vehicles
            .OrderBy(v => v.Make).ThenBy(v => v.Model)
            .Select(VehicleView.Projection)
            .ToListAsync();
        var entries = (await db.FuelEntries
                .OrderByDescending(f => f.Date).ThenByDescending(f => f.Id)
                .Select(FuelEntryView.Projection)
                .ToListAsync())
            .ToLookup(f => f.VehicleId);

        var motReadings = await MileageTrend.MotReadingsAsync(db);

        var today = Reminders.UkToday();
        var dueDates = vehicles.ToDictionary(v => v.Id, v => v.DueDates(today, MileageTrend.From(entries[v.Id], motReadings[v.Id])));
        ComingUp = dueDates.Values.SelectMany(d => d).Where(d => d.IsSoon)
            .OrderBy(d => d.Date).ThenBy(d => d.VehicleName).ThenBy(d => d.Kind)
            .ToList();

        var expenseLines = await db.ExpenseLines
            .Select(l => new CostOfOwnership.ExpenseLineCost(l.Expense!.VehicleId, l.Expense.Date, l.Category, l.Net + l.Vat, l.CoversMonths))
            .ToListAsync();
        var policies = await db.InsurancePolicies.Select(InsurancePolicyView.Projection).ToListAsync();
        var costs = CostOfOwnership.Costs(entries.SelectMany(e => e), expenseLines, policies);

        var costsByVehicle = costs.ToLookup(c => c.VehicleId);
        // Odometer readings: fill-ups', MOT tests' and services' (not estimated ones).
        var serviceReadings = (await db.ServiceRecords.Where(s => !s.MileageEstimated)
                .Select(s => new { s.VehicleId, s.Date, s.Mileage }).ToListAsync())
            .ToLookup(s => s.VehicleId, s => (s.Date, Odometer: s.Mileage));
        var readings = vehicles.ToDictionary(v => v.Id, v => entries[v.Id].Where(e => e.Odometer is not null)
            .Select(e => (e.Date, Odometer: e.Odometer!.Value)).Concat(motReadings[v.Id]).Concat(serviceReadings[v.Id]).ToList());
        // Entries are newest first.
        var fillUps = vehicles.ToDictionary(v => v.Id, v => entries[v.Id].Any() ? (entries[v.Id].Last().Date, entries[v.Id].First().Date) : ((DateOnly, DateOnly)?)null);
        MileCost PerMile(VehicleView v, DateOnly from, DateOnly to) =>
            CostPerMile.For(costsByVehicle[v.Id], readings[v.Id], fillUps[v.Id], from, to, v.PurchasedDate, v.DisposedDate, today);
        Ownership OwnershipOf(VehicleView v, DateOnly from) =>
            new(Math.Round(costsByVehicle[v.Id].Sum(c => c.Between(from, today)), 2), PerMile(v, from, today));

        var yearAgo = today.AddYears(-1);
        // Vehicles disposed of keep their costs in the charts, but have no card.
        Cards = vehicles.Where(v => !v.IsDisposed(today)).Select(v => new VehicleCard(
                v,
                stats.Summarise(entries[v.Id]),
                stats.Summarise(entries[v.Id], yearAgo),
                entries[v.Id].FirstOrDefault(),
                dueDates[v.Id],
                OwnershipOf(v, DateOnly.MinValue),
                OwnershipOf(v, yearAgo)))
            .OrderByDescending(c => c.Last?.Date)
            .ToList();

        Years = CostStats.Years(costs, today);
        YearPencePerMile = Years.ToDictionary(y => y.Year, y => vehicles
            .Select(v => PerMile(v, new DateOnly(y.Year, 1, 1), new DateOnly(y.Year, 12, 31)))
            .Aggregate(MileCost.None, (sum, m) => sum + m).PencePerMile);
        if (Years.Count > 0)
        {
            // Every vehicle keeps its name in both charts.
            var duplicateNames = vehicles.GroupBy(v => v.DisplayName).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
            var names = vehicles.ToDictionary(v => v.Id, v => duplicateNames.Contains(v.DisplayName) ? $"{v.DisplayName} ({v.RegistrationNumber})" : v.DisplayName);
            var ids = vehicles.Select(v => v.Id).ToList();
            string Json(CostBreakdown spend) => JsonSerializer.Serialize(new
            {
                labels = spend.Labels,
                vehicles = spend.Vehicles.Select(v => new { id = v.VehicleId, fuel = v.Fuel, maintenance = v.Maintenance, annual = v.Annual })
            });
            var yearly = CostStats.Yearly(costs, ids, today);
            MonthlySpendJson = Json(CostStats.Monthly(costs, ids, today));
            YearlySpendJson = Json(yearly);
            SpendVehicles = yearly.Vehicles.Select(v => (v.VehicleId, names[v.VehicleId])).ToList();
            YearOnYearJson = JsonSerializer.Serialize(Years.Select(y => new { year = y.Year, cumulative = y.Cumulative }));
        }
    }
}
