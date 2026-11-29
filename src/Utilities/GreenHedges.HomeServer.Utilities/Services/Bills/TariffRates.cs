using Microsoft.EntityFrameworkCore;
using GreenHedges.HomeServer.Utilities.Data;
using GreenHedges.HomeServer.Utilities.Models;
using GreenHedges.HomeServer.Utilities.Services.Statements;

namespace GreenHedges.HomeServer.Utilities.Services.Bills;

/// <summary>The rates over time, worked out from the imported statements (<see cref="TariffHistory"/>).</summary>
/// <param name="Statements">How many statements they come from.</param>
/// <param name="WithoutHeaders">Statements imported before their tariffs and VAT were kept: read them again for those.</param>
public sealed record TariffRatesView(List<UtilityRates> Utilities, int Statements, int WithoutHeaders);

/// <summary>Loads the imported statements as they were read (never their PDFs) and works out the rates from them.</summary>
public class TariffRates(AppDbContext db)
{
    public async Task<TariffRatesView> LoadAsync()
    {
        var charge = BillsFormat.AsCharge;
        var statements = await db.Statements
            .Select(s => new
            {
                s.Account!.Supplier, s.StatementDate, s.CoveringFrom, s.CoveringTo,
                Lines = s.Lines.OrderBy(l => l.Position).AsQueryable().Select(charge).ToList(),
                Tariffs = s.Tariffs.Select(t => new StatementTariff(t.Utility, t.Name, t.Ends, t.ExitFee)).ToList(),
                Vat = s.VatRates.Select(v => new StatementVat(v.Rate, v.Amount)).ToList(),
                VatChanges = s.VatChanges.Select(v => new VatChange(v.Utility, v.On, v.Rate)).ToList()
            })
            .AsSplitQuery()
            .ToListAsync();

        var contents = statements.Select(s => new StatementContents(s.Supplier, s.StatementDate, s.CoveringFrom, s.CoveringTo,
            s.Tariffs, s.Lines, new Dictionary<UtilityType, decimal>(), s.Vat, s.VatChanges)).ToList();

        return new TariffRatesView(TariffHistory.Work(contents), statements.Count, statements.Count(s => s.Vat.Count == 0));
    }
}
