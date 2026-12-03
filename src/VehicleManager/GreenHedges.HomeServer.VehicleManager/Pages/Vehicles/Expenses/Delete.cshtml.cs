using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using GreenHedges.HomeServer.VehicleManager.Data;
using GreenHedges.HomeServer.VehicleManager.ViewModels;

namespace GreenHedges.HomeServer.VehicleManager.Pages.Vehicles.Expenses;

public class DeleteModel(AppDbContext db) : ExpensePageModel(db)
{
    public ExpenseView Expense { get; private set; } = new();

    public async Task<IActionResult> OnGetAsync(int id)
    {
        if (!await LoadVehicleAsync()) return NotFound();
        var expense = await Db.Expenses.Where(x => x.Id == id && x.VehicleId == VehicleId)
            .Select(ExpenseView.Projection).FirstOrDefaultAsync();
        if (expense is null) return NotFound();
        Expense = expense;
        return Page();
    }

    /// <summary>Deletes the expense; its lines go with it (FK cascade).</summary>
    public async Task<IActionResult> OnPostAsync(int id)
    {
        if (await Db.Expenses.Where(x => x.Id == id && x.VehicleId == VehicleId).ExecuteDeleteAsync() > 0)
            TempData["Message"] = "Expense deleted.";
        return RedirectToVehicle();
    }
}
