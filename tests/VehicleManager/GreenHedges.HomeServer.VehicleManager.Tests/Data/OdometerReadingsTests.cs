using GreenHedges.HomeServer.VehicleManager.Models;
using GreenHedges.HomeServer.VehicleManager.Services;
using GreenHedges.HomeServer.VehicleManager.Tests.Infrastructure;

namespace GreenHedges.HomeServer.VehicleManager.Tests.Data;

public class OdometerReadingsTests : DatabaseTest
{
    private static Expense Expense(int vehicleId, DateOnly date, int? mileage, bool estimated = false) =>
        new() { VehicleId = vehicleId, Date = date, Supplier = "Test Motors", Mileage = mileage, MileageEstimated = estimated };

    /// <summary>A vehicle with one of each kind of reading, and records that aren't readings. Returns its id and its expense's and service's.</summary>
    private async Task<(int Vehicle, int Service, int Expense)> AddVehicleWithReadingsAsync()
    {
        await using var db = Db();
        var vehicle = await TestData.AddVehicleAsync(db);
        var other = await TestData.AddVehicleAsync(db, FakeVehicleApis.NewRegistration());
        (await TestData.AddFillUpAsync(db, vehicle.Id, new DateOnly(2026, 1, 1), ("Shell", "Meadowbank"))).Odometer = 10_000;
        vehicle.MotTests.Add(new MotTest { CompletedDate = new DateTime(2026, 3, 1, 10, 0, 0), Passed = true, Odometer = 19_312, OdometerInKilometres = true });
        var service = new ServiceRecord { VehicleId = vehicle.Id, Date = new DateOnly(2026, 5, 1), Mileage = 14_000, Garage = "Test Motors" };
        db.ServiceRecords.AddRange(service,
            new ServiceRecord { VehicleId = vehicle.Id, Date = new DateOnly(2026, 6, 1), Mileage = 99_999, MileageEstimated = true, Garage = "Test Motors" });
        var expense = Expense(vehicle.Id, new DateOnly(2026, 7, 1), 16_000);
        db.Expenses.AddRange(expense,
            Expense(vehicle.Id, new DateOnly(2026, 8, 1), 99_999, estimated: true),
            Expense(vehicle.Id, new DateOnly(2026, 9, 1), null),
            Expense(other.Id, new DateOnly(2026, 7, 1), 50_000));
        await db.SaveChangesAsync();
        return (vehicle.Id, service.Id, expense.Id);
    }

    [DatabaseFact]
    public async Task Fill_ups_MOTs_and_services_and_expenses_with_a_read_mileage_are_readings()
    {
        var (id, _, _) = await AddVehicleWithReadingsAsync();

        await using var db = Db();
        Assert.Equal([
            new(new DateOnly(2026, 1, 1), 10_000, "a fill-up"),
            new(new DateOnly(2026, 3, 1), 12_000, "the MOT"),     // in kilometres
            new(new DateOnly(2026, 5, 1), 14_000, "a service"),
            new MileageReading(new DateOnly(2026, 7, 1), 16_000, "an expense")
        ], (await OdometerReadings.ForVehicleAsync(db, id)).OrderBy(r => r.Date));
    }

    [DatabaseFact]
    public async Task The_service_or_expense_being_edited_is_left_out()
    {
        var (id, service, expense) = await AddVehicleWithReadingsAsync();

        await using var db = Db();
        Assert.DoesNotContain(await OdometerReadings.ForVehicleAsync(db, id, exceptServiceId: service), r => r.Source == "a service");
        Assert.DoesNotContain(await OdometerReadings.ForVehicleAsync(db, id, exceptExpenseId: expense), r => r.Source == "an expense");
    }

    [DatabaseFact]
    public async Task The_trend_counts_services_and_expenses()
    {
        var (id, _, _) = await AddVehicleWithReadingsAsync();

        // The latest is the expense's: 6,000 miles in the 6 months since the earliest of them (the fill-up).
        await using var db = Db();
        var trend = (await MileageTrend.ForVehiclesAsync(db))[id];
        Assert.Equal((new DateOnly(2026, 7, 1), 16_000), (trend.LatestDate, trend.LatestOdometer));
        Assert.Equal(6_000.0 / (new DateOnly(2026, 7, 1).DayNumber - new DateOnly(2026, 1, 1).DayNumber), trend.MilesPerDay, 6);
    }
}
