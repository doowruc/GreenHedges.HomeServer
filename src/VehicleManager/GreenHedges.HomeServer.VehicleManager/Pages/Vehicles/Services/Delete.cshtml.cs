using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using GreenHedges.HomeServer.VehicleManager.Data;
using GreenHedges.HomeServer.VehicleManager.ViewModels;

namespace GreenHedges.HomeServer.VehicleManager.Pages.Vehicles.Services;

public class DeleteModel(AppDbContext db) : ServicePageModel(db)
{
    public ServiceRecordView Service { get; private set; } = new();

    /// <summary>How many expenses are for this service: they stay, without the link.</summary>
    public int Expenses { get; private set; }

    public async Task<IActionResult> OnGetAsync(int id)
    {
        if (!await LoadVehicleAsync()) return NotFound();
        var service = await Db.ServiceRecords.Where(s => s.Id == id && s.VehicleId == VehicleId)
            .Select(ServiceRecordView.Projection).FirstOrDefaultAsync();
        if (service is null) return NotFound();
        Service = service;
        Expenses = await Db.Expenses.CountAsync(x => x.ServiceRecordId == id);
        return Page();
    }

    /// <summary>
    /// Deletes the service, unlinking its expenses first (the database won't: see <c>Expense.ServiceRecordId</c>).
    /// The next service's due date and mileage are left as they are.
    /// </summary>
    public async Task<IActionResult> OnPostAsync(int id)
    {
        // The retrying execution strategy needs the whole transaction inside it.
        var deleted = await Db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await Db.Database.BeginTransactionAsync();
            await Db.Expenses.Where(x => x.ServiceRecordId == id && x.VehicleId == VehicleId)
                .ExecuteUpdateAsync(x => x.SetProperty(e => e.ServiceRecordId, (int?)null));
            var count = await Db.ServiceRecords.Where(s => s.Id == id && s.VehicleId == VehicleId).ExecuteDeleteAsync();
            await transaction.CommitAsync();
            return count;
        });
        if (deleted > 0) TempData["Message"] = "Service deleted.";
        return RedirectToVehicle();
    }
}
