using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using GreenHedges.HomeServer.Utilities.Data;
using GreenHedges.HomeServer.Utilities.Services.Bills;
using GreenHedges.HomeServer.Utilities.Services.Statements;

namespace GreenHedges.HomeServer.Utilities.Pages.Bills;

/// <summary>A statement's header, without its PDF.</summary>
public sealed record StatementHeader(int Id, Supplier Supplier, DateOnly StatementDate, DateOnly CoveringFrom, DateOnly CoveringTo,
    decimal Vat, string FileName);

/// <summary>One statement: its lines, by fuel then the account's payments, as printed; and its PDF.</summary>
public class DetailsModel(AppDbContext db) : PageModel
{
    public StatementHeader Statement { get; private set; } = null!;

    public List<StatementCharge> Lines { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(int id)
    {
        if (await db.Statements.Where(s => s.Id == id)
                .Select(s => new StatementHeader(s.Id, s.Account!.Supplier, s.StatementDate, s.CoveringFrom, s.CoveringTo, s.Vat, s.FileName))
                .FirstOrDefaultAsync() is not { } statement)
            return NotFound();
        Statement = statement;
        Lines = await db.StatementLines.Where(l => l.StatementId == id).OrderBy(l => l.Position).Select(BillsFormat.AsCharge).ToListAsync();
        return Page();
    }

    /// <summary>The statement's PDF, as uploaded.</summary>
    public async Task<IActionResult> OnGetPdfAsync(int id)
    {
        var pdf = await db.Statements.Where(s => s.Id == id).Select(s => new { s.FileName, s.Pdf }).FirstOrDefaultAsync();
        return pdf is null ? NotFound() : File(pdf.Pdf, "application/pdf", pdf.FileName);
    }
}
