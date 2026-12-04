using Microsoft.AspNetCore.Mvc;
using GreenHedges.HomeServer.VehicleManager.Data;
using GreenHedges.HomeServer.VehicleManager.Models;
using GreenHedges.HomeServer.VehicleManager.Services;
using GreenHedges.HomeServer.VehicleManager.ViewModels;

namespace GreenHedges.HomeServer.VehicleManager.Pages.Vehicles.Expenses;

public class CreateModel(AppDbContext db) : ExpensePageModel(db)
{
    [BindProperty]
    public ExpenseInput Expense { get; set; } = new();

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await LoadVehicleAsync()) return NotFound();
        await LoadSuggestionsAsync();
        Expense.Date = Reminders.UkToday();
        Expense.Lines.Add(new ExpenseLineInput());
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!await LoadVehicleAsync()) return NotFound();
        await ValidateAsync(Expense, nameof(Expense));
        if (!ModelState.IsValid)
        {
            if (Expense.Lines.Count == 0) Expense.Lines.Add(new ExpenseLineInput());
            await LoadSuggestionsAsync();
            return Page();
        }

        var expense = new Expense { VehicleId = VehicleId };
        Expense.ApplyTo(expense);
        Db.Expenses.Add(expense);
        await Db.SaveChangesAsync();

        TempData["Message"] = $"Added the expense on {expense.Date:dd/MM/yyyy}: {expense.Lines.Sum(l => l.Net + l.Vat):C}.";
        return RedirectToVehicle();
    }
}
