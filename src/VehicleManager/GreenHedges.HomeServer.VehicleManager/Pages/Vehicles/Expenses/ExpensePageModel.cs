using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using GreenHedges.HomeServer.VehicleManager.Data;
using GreenHedges.HomeServer.VehicleManager.Models;
using GreenHedges.HomeServer.VehicleManager.Services;
using GreenHedges.HomeServer.VehicleManager.ViewModels;

namespace GreenHedges.HomeServer.VehicleManager.Pages.Vehicles.Expenses;

/// <summary>
/// Base for a vehicle's expense pages, routed under <c>/Vehicles/{vehicleId}/Expenses</c>. Links and redirects between
/// them must pass <c>vehicleId</c> (ASP.NET doesn't carry it over to a different page).
/// </summary>
public abstract class ExpensePageModel(AppDbContext db) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public int VehicleId { get; set; }

    public string VehicleName { get; private set; } = string.Empty;
    public string RegistrationNumber { get; private set; } = string.Empty;

    private DisposalMethod? _disposalMethod;
    private DateOnly? _disposedDate;

    protected AppDbContext Db => db;

    /// <summary>Loads the vehicle from the URL; false if it isn't one of the user's.</summary>
    protected async Task<bool> LoadVehicleAsync()
    {
        var vehicle = await db.Vehicles.Where(v => v.Id == VehicleId)
            .Select(v => new { v.Make, v.Model, v.RegistrationNumber, v.DisposalMethod, v.DisposedDate }).FirstOrDefaultAsync();
        if (vehicle is null) return false;
        VehicleName = $"{vehicle.Make} {vehicle.Model}".Trim();
        RegistrationNumber = vehicle.RegistrationNumber;
        _disposalMethod = vehicle.DisposalMethod;
        _disposedDate = vehicle.DisposedDate;
        return true;
    }

    /// <summary>
    /// Suggestions for <c>_ExpenseForm</c>, which reads them from <c>ViewData["Suppliers"]</c>: every supplier of any
    /// vehicle's expenses, and every garage of its services.
    /// </summary>
    protected async Task LoadSuggestionsAsync()
    {
        var suppliers = await db.Expenses.Select(x => x.Supplier).Distinct().ToListAsync();
        suppliers.AddRange(await db.ServiceRecords.Select(s => s.Garage).Distinct().ToListAsync());
        ViewData["Suppliers"] = JsonSerializer.Serialize(suppliers.Distinct(StringComparer.OrdinalIgnoreCase).Order());
        ViewData["MotTests"] = await MotTestOptionsAsync();
        ViewData["Services"] = await db.ServiceRecords.Where(s => s.VehicleId == VehicleId)
            .OrderByDescending(s => s.Date).ThenByDescending(s => s.Id)
            .Select(s => new ServiceOption(s.Id, s.Date, s.Garage, s.Mileage, s.MileageEstimated)).ToListAsync();
    }

    /// <summary>The vehicle's MOT tests, newest first (a same-day retest's pass before its failure), for the form's MOT test choice.</summary>
    private async Task<List<MotTestOption>> MotTestOptionsAsync() =>
        MotTestView.NewestFirst(await db.MotTests.Where(t => t.VehicleId == VehicleId).Select(MotTestView.Projection).ToListAsync())
            .Select(t => new MotTestOption(t.Id, t.Date, t.Passed, t.Miles)).ToList();

    /// <summary>
    /// Checks what the attributes can't: an expense can't be after the vehicle went, or in the future, and its MOT test
    /// and service must be the vehicle's. Without a mileage, a linked test's recorded mileage is used, or else a linked
    /// service's (estimated if the service's was).
    /// </summary>
    protected async Task ValidateAsync(ExpenseInput input, string prefix)
    {
        if (input.MotTestId is { } testId)
        {
            var test = await db.MotTests.Where(t => t.Id == testId && t.VehicleId == VehicleId)
                .Select(t => new { t.Odometer, t.OdometerInKilometres }).FirstOrDefaultAsync();
            if (test is null)
                ModelState.AddModelError($"{prefix}.MotTestId", "Choose one of this vehicle's MOT tests.");
            else if (input.Mileage is null && test.Odometer is { } odometer)
            {
                input.Mileage = MileageTrend.Miles(odometer, test.OdometerInKilometres);
                input.MileageEstimated = false;
            }
        }

        if (input.ServiceRecordId is { } serviceId)
        {
            var service = await db.ServiceRecords.Where(s => s.Id == serviceId && s.VehicleId == VehicleId)
                .Select(s => new { s.Mileage, s.MileageEstimated }).FirstOrDefaultAsync();
            if (service is null)
                ModelState.AddModelError($"{prefix}.ServiceRecordId", "Choose one of this vehicle's services.");
            else if (input.Mileage is null)
                (input.Mileage, input.MileageEstimated) = (service.Mileage, service.MileageEstimated);
        }

        if (input.Date is not { } date) return;
        if (_disposedDate is { } gone && date > gone)
            ModelState.AddModelError($"{prefix}.Date", $"The vehicle was {VehicleView.DisposalNames(_disposalMethod!.Value).ToLowerInvariant()} on {gone:dd/MM/yyyy}.");
        if (date > Reminders.UkToday().AddDays(1))
            ModelState.AddModelError($"{prefix}.Date", "Date can't be in the future.");
    }

    /// <summary>
    /// The form's Estimate button (<c>?handler=Estimate&amp;date=</c>, on Create or Edit): the vehicle's mileage on
    /// <paramref name="date"/> from its other odometer readings, as <c>{ mileage, basis }</c> (mileage null when there
    /// aren't enough). On Edit, <paramref name="id"/> (from the route) leaves out the expense being edited.
    /// </summary>
    public async Task<IActionResult> OnGetEstimateAsync(DateOnly date, int? id)
    {
        if (!await LoadVehicleAsync()) return NotFound();
        var estimate = MileageEstimate.For(await MileageEstimate.ReadingsAsync(db, VehicleId, exceptExpenseId: id), date);
        return new JsonResult(new
        {
            mileage = estimate?.Mileage,
            basis = estimate?.Basis ?? "There aren't enough odometer readings (fill-ups, MOTs, services or other expenses) to estimate from."
        });
    }

    /// <summary>Back to the vehicle's page, on its Expenses tab.</summary>
    protected RedirectToPageResult RedirectToVehicle() => RedirectToPage("/Vehicles/Details", new { id = VehicleId, tab = DetailsModel.ExpensesTab });
}
