using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using GreenHedges.HomeServer.Utilities.Data;
using GreenHedges.HomeServer.Utilities.Models;
using GreenHedges.HomeServer.Utilities.Services.Statements;

namespace GreenHedges.HomeServer.Utilities.Pages.Bills;

/// <summary>A statement in the list: each utility's lines added up, its VAT, and what was paid in (or refunded).</summary>
public sealed record StatementRow(int Id, Supplier Supplier, DateOnly StatementDate, DateOnly CoveringFrom, DateOnly CoveringTo,
    decimal Electricity, decimal Gas, decimal Water, decimal Vat, decimal Payments)
{
    /// <summary>A utility's lines added up.</summary>
    public decimal For(UtilityType utility) => utility switch
    {
        UtilityType.Electricity => Electricity,
        UtilityType.Gas => Gas,
        _ => Water
    };

    /// <summary>Its charges, with VAT.</summary>
    public decimal Total => Electricity + Gas + Water + Vat;

    /// <summary>The days it covers, read to read: "1 Oct to 1 Nov" is 31 (the 1st of November is the next statement's).</summary>
    public int Days => CoveringTo.DayNumber - CoveringFrom.DayNumber;

    /// <summary>
    /// <see cref="Total"/> a week on average over <see cref="Days"/>; null for a statement covering no days. A re-issued
    /// statement's total is net of cancelling an earlier one's estimates, so its figure is too.
    /// </summary>
    public decimal? PerWeek => Days > 0 ? Total / Days * 7 : null;
}

/// <summary>The imported statements, newest first.</summary>
public class IndexModel(AppDbContext db) : PageModel
{
    public List<StatementRow> Statements { get; private set; } = [];

    /// <summary>The utilities the statements charge, a column each.</summary>
    public List<UtilityType> Utilities { get; private set; } = [];

    public async Task OnGetAsync()
    {
        // Projected: never the PDFs.
        Statements = await db.Statements
            .OrderByDescending(s => s.StatementDate).ThenByDescending(s => s.CoveringTo)
            .Select(s => new StatementRow(s.Id, s.Account!.Supplier, s.StatementDate, s.CoveringFrom, s.CoveringTo,
                s.Lines.Where(l => l.Utility == UtilityType.Electricity).Sum(l => l.Amount),
                s.Lines.Where(l => l.Utility == UtilityType.Gas).Sum(l => l.Amount),
                s.Lines.Where(l => l.Utility == UtilityType.Water).Sum(l => l.Amount),
                s.Vat,
                -s.Lines.Where(l => l.Kind == ChargeKind.Payment).Sum(l => l.Amount)))
            .ToListAsync();
        // Utility is stored as text: which ones there are is worked out here, not in SQL.
        var charged = await db.StatementLines.Where(l => l.Utility != null).Select(l => l.Utility!.Value).Distinct().ToListAsync();
        Utilities = charged.Order().ToList();
    }
}
