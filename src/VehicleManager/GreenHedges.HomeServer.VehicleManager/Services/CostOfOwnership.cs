using GreenHedges.HomeServer.VehicleManager.Models;
using GreenHedges.HomeServer.VehicleManager.ViewModels;

namespace GreenHedges.HomeServer.VehicleManager.Services;

/// <summary>
/// Everything a vehicle has cost, as <see cref="Cost"/>s for <see cref="CostStats"/>: fill-ups (after vouchers) as
/// fuel on their date; expense lines (with VAT) as maintenance on the invoice date, or, for an MOT, tax or breakdown
/// cover, as annual costs spread over the 12 months from it (a tax line over the months it covers); and each vehicle's
/// share of its insurance policies (<see cref="InsuranceCosts.Share"/>) as annual costs spread over its time on them.
/// </summary>
public static class CostOfOwnership
{
    /// <summary>An expense line, with its expense's vehicle and date.</summary>
    public sealed record ExpenseLineCost(int VehicleId, DateOnly Date, ExpenseCategory Category, decimal Total, int? CoversMonths);

    public static List<Cost> Costs(IEnumerable<FuelEntryView> fillUps, IEnumerable<ExpenseLineCost> expenseLines, IEnumerable<InsurancePolicyView> policies)
    {
        var costs = fillUps.Select(f => new Cost(f.VehicleId, CostGroup.Fuel, f.Date, f.Date, f.TotalCost)).ToList();
        foreach (var l in expenseLines)
        {
            var group = Cost.GroupFor(l.Category);
            var to = group == CostGroup.Annual ? l.Date.AddMonths(l.CoversMonths ?? 12).AddDays(-1) : l.Date;
            costs.Add(new Cost(l.VehicleId, group, l.Date, to, l.Total));
        }
        foreach (var policy in policies)
            foreach (var period in policy.Vehicles)
            {
                // Cover to 23:59 ends that day; to midnight, the day before.
                var from = DateOnly.FromDateTime(period.From);
                var to = DateOnly.FromDateTime(period.To.TimeOfDay == TimeSpan.Zero ? period.To.AddDays(-1) : period.To);
                costs.Add(new Cost(period.VehicleId, CostGroup.Annual, from, to < from ? from : to, InsuranceCosts.Share(policy, period)));
            }
        return costs;
    }
}
