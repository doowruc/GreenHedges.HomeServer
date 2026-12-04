using Microsoft.EntityFrameworkCore;
using GreenHedges.HomeServer.VehicleManager.Data;

namespace GreenHedges.HomeServer.VehicleManager.Services;

/// <summary>
/// The one place odometer readings come from, for the mileage trend (<see cref="MileageTrend"/>), the forms' Estimate
/// button (<see cref="MileageEstimate"/>), pence per mile (<see cref="CostPerMile"/>) and pre-renewal: every record
/// with a mileage that was read off the odometer. That's fill-ups, MOT tests (in miles), and services and expenses
/// whose mileage wasn't estimated (an estimate is worked out from the others, so it would only count them twice).
/// </summary>
public static class OdometerReadings
{
    /// <summary>
    /// The current user's readings by vehicle id, for <paramref name="vehicleIds"/> (all their vehicles when null).
    /// <paramref name="exceptServiceId"/> and <paramref name="exceptExpenseId"/> leave out the one being edited.
    /// </summary>
    public static async Task<ILookup<int, MileageReading>> ForVehiclesAsync(AppDbContext db, IReadOnlyCollection<int>? vehicleIds = null,
        int? exceptServiceId = null, int? exceptExpenseId = null)
    {
        var fillUps = await db.FuelEntries.Where(f => (vehicleIds == null || vehicleIds.Contains(f.VehicleId)) && f.Odometer != null)
            .Select(f => new { f.VehicleId, f.Date, Odometer = f.Odometer!.Value }).ToListAsync();
        var motTests = await db.MotTests.Where(t => (vehicleIds == null || vehicleIds.Contains(t.VehicleId)) && t.Odometer != null)
            .Select(t => new { t.VehicleId, t.CompletedDate, Odometer = t.Odometer!.Value, t.OdometerInKilometres }).ToListAsync();
        var services = await db.ServiceRecords
            .Where(s => (vehicleIds == null || vehicleIds.Contains(s.VehicleId)) && !s.MileageEstimated && s.Id != exceptServiceId)
            .Select(s => new { s.VehicleId, s.Date, s.Mileage }).ToListAsync();
        var expenses = await db.Expenses
            .Where(x => (vehicleIds == null || vehicleIds.Contains(x.VehicleId)) && x.Mileage != null && !x.MileageEstimated && x.Id != exceptExpenseId)
            .Select(x => new { x.VehicleId, x.Date, Mileage = x.Mileage!.Value }).ToListAsync();

        return fillUps.Select(f => (f.VehicleId, Reading: new MileageReading(f.Date, f.Odometer, "a fill-up")))
            .Concat(motTests.Select(t => (t.VehicleId, Reading: new MileageReading(
                Reminders.UkDate(t.CompletedDate), MileageTrend.Miles(t.Odometer, t.OdometerInKilometres), "the MOT"))))
            .Concat(services.Select(s => (s.VehicleId, Reading: new MileageReading(s.Date, s.Mileage, "a service"))))
            .Concat(expenses.Select(x => (x.VehicleId, Reading: new MileageReading(x.Date, x.Mileage, "an expense"))))
            .ToLookup(r => r.VehicleId, r => r.Reading);
    }

    /// <summary>One vehicle's readings (see <see cref="ForVehiclesAsync"/>).</summary>
    public static async Task<List<MileageReading>> ForVehicleAsync(AppDbContext db, int vehicleId, int? exceptServiceId = null, int? exceptExpenseId = null) =>
        (await ForVehiclesAsync(db, [vehicleId], exceptServiceId, exceptExpenseId))[vehicleId].ToList();
}
