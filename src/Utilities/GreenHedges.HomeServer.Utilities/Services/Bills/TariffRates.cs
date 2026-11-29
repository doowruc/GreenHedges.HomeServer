using Microsoft.EntityFrameworkCore;
using GreenHedges.HomeServer.Utilities.Data;
using GreenHedges.HomeServer.Utilities.Models;
using GreenHedges.HomeServer.Utilities.Services.Statements;

namespace GreenHedges.HomeServer.Utilities.Services.Bills;

/// <summary>The rates over time, worked out from the imported statements (<see cref="TariffHistory"/>).</summary>
/// <param name="Statements">How many statements they come from.</param>
/// <param name="WithoutHeaders">
/// Statements imported before their tariffs and VAT were kept: read them again for those. One with none of what a
/// header gives (VAT, a tariff, or water's waste water share), as a water statement has no VAT or tariff.
/// </param>
/// <param name="HasAccount">Whether there's an account to enter rates for (made by the first import).</param>
/// <param name="Suppliers">The suppliers there are accounts with: a utility's rates can be entered once its supplier's is.</param>
/// <param name="Contents">The statements as they were read, for working out costs.</param>
public sealed record TariffRatesView(List<UtilityRates> Utilities, int Statements, int WithoutHeaders, bool HasAccount,
    List<StatementContents> Contents, IReadOnlyList<Supplier>? Suppliers = null);

/// <summary>
/// Loads the imported statements as they were read (never their PDFs) and the rates and tariffs entered by hand, and
/// works out the rates from them, up to today.
/// </summary>
public class TariffRates(AppDbContext db, TimeProvider time)
{
    public async Task<TariffRatesView> LoadAsync()
    {
        var charge = BillsFormat.AsCharge;
        var statements = await db.Statements
            .Select(s => new
            {
                s.Account!.Supplier, s.StatementDate, s.CoveringFrom, s.CoveringTo, s.ReturnToSewer,
                Lines = s.Lines.OrderBy(l => l.Position).AsQueryable().Select(charge).ToList(),
                Tariffs = s.Tariffs.Select(t => new StatementTariff(t.Utility, t.Name, t.Ends, t.ExitFee)).ToList(),
                Vat = s.VatRates.Select(v => new StatementVat(v.Rate, v.Amount)).ToList(),
                VatChanges = s.VatChanges.Select(v => new VatChange(v.Utility, v.On, v.Rate)).ToList()
            })
            .AsSplitQuery()
            .ToListAsync();

        var contents = statements.Select(s => new StatementContents(s.Supplier, s.StatementDate, s.CoveringFrom, s.CoveringTo,
            s.Tariffs, s.Lines, new Dictionary<UtilityType, decimal>(), s.Vat, s.VatChanges, ReturnToSewer: s.ReturnToSewer)).ToList();

        var enteredRates = await db.EnteredRates
            .Select(r => new EnteredRateInfo(r.Id, r.Utility, r.Kind, r.From, r.Value, r.Service)).ToListAsync();
        var enteredTariffs = await db.EnteredTariffs
            .Select(t => new EnteredTariffInfo(t.Id, t.Utility, t.Name, t.StartsOn, t.EndsOn, t.ExitFee)).ToListAsync();
        var today = DateOnly.FromDateTime(time.GetLocalNow().DateTime);
        var suppliers = await db.Accounts.Select(a => a.Supplier).ToListAsync();

        return new TariffRatesView(TariffHistory.Work(contents, today, enteredRates, enteredTariffs), statements.Count,
            statements.Count(s => s.Vat.Count == 0 && s.Tariffs.Count == 0 && s.ReturnToSewer is null), suppliers.Count > 0, contents, suppliers);
    }
}
