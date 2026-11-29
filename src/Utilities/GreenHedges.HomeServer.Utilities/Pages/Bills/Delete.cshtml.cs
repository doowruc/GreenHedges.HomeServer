using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using GreenHedges.HomeServer.Utilities.Data;
using GreenHedges.HomeServer.Utilities.Services.Bills;

namespace GreenHedges.HomeServer.Utilities.Pages.Bills;

/// <summary>Deletes a statement and its lines (they go with it), so it can be imported again.</summary>
public class DeleteModel(AppDbContext db) : PageModel
{
    public string Description { get; private set; } = string.Empty;

    public async Task<IActionResult> OnGetAsync(int id)
    {
        var statement = await db.Statements.Where(s => s.Id == id)
            .Select(s => new { s.StatementDate, s.CoveringFrom, s.CoveringTo }).FirstOrDefaultAsync();
        if (statement is null) return NotFound();
        Description = $"the statement of {BillsFormat.Date(statement.StatementDate)}, covering {BillsFormat.Dates(statement.CoveringFrom, statement.CoveringTo)}";
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int id)
    {
        // Its lines go too: the database cascades the delete.
        await db.Statements.Where(s => s.Id == id).ExecuteDeleteAsync();
        TempData["Message"] = "Statement deleted.";
        return RedirectToPage("Index");
    }
}
