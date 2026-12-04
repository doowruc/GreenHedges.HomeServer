using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using GreenHedges.HomeServer.Common.Web.Data;
using GreenHedges.HomeServer.VehicleManager.Data;
using GreenHedges.HomeServer.VehicleManager.ViewModels;

namespace GreenHedges.HomeServer.VehicleManager.Pages.Vehicles.Expenses;

public class EditModel(AppDbContext db) : ExpensePageModel(db)
{
    [BindProperty]
    public ExpenseInput Expense { get; set; } = new();

    public async Task<IActionResult> OnGetAsync(int id)
    {
        if (!await LoadVehicleAsync()) return NotFound();
        var expense = await Db.Expenses.Where(x => x.Id == id && x.VehicleId == VehicleId)
            .Select(ExpenseInput.Projection).FirstOrDefaultAsync();
        if (expense is null) return NotFound();
        Expense = expense;
        await LoadSuggestionsAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int id)
    {
        if (!await LoadVehicleAsync()) return NotFound();
        var existing = await Db.Expenses.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.VehicleId == VehicleId);
        if (existing is null) return NotFound();
        await ValidateAsync(Expense, nameof(Expense));
        if (!ModelState.IsValid)
        {
            if (Expense.Lines.Count == 0) Expense.Lines.Add(new ExpenseLineInput());
            await LoadSuggestionsAsync();
            return Page();
        }

        Expense.ApplyTo(existing);
        // The lines are separate rows, so changing only them wouldn't touch the expense itself. Mark it modified so its
        // audit columns and RowVersion change, and conflicting edits are detected.
        Db.Entry(existing).Property(x => x.ModifiedDate).IsModified = true;
        if (!await Db.TrySaveEditAsync(existing, Expense.RowVersion))
        {
            if (Db.Entry(existing).State == EntityState.Detached) return NotFound();
            ModelState.AddModelError(string.Empty,
                "Someone changed this expense after you opened it, so your changes haven't been saved. " +
                "Reload the page to see the latest version, or save again to overwrite it with yours.");
            Expense.RowVersion = existing.RowVersion;
            ModelState.Remove("Expense.RowVersion");
            await LoadSuggestionsAsync();
            return Page();
        }

        TempData["Message"] = "Expense updated.";
        return RedirectToVehicle();
    }
}
