using Microsoft.EntityFrameworkCore;
using GreenHedges.HomeServer.Utilities.Data;
using GreenHedges.HomeServer.Utilities.Models;
using GreenHedges.HomeServer.Utilities.Services.Statements;
using GreenHedges.HomeServer.Utilities.Tests.Infrastructure;

namespace GreenHedges.HomeServer.Utilities.Tests.Data;

/// <summary>Bills' tables: who sees what, and what the database itself enforces.</summary>
public class BillsDataTests : DatabaseTest
{
    private static readonly DateOnly From = new(2030, 3, 5), To = new(2030, 4, 4), Dated = new(2030, 4, 5);

    private static Statement NewStatement(DateOnly? statementDate = null) => new()
    {
        StatementDate = statementDate ?? Dated, CoveringFrom = From, CoveringTo = To, Vat = 1.23m, FileName = "s.pdf", Pdf = [1, 2, 3],
        Lines =
        [
            new StatementLine { Position = 1, Utility = UtilityType.Gas, Kind = ChargeKind.Usage, Description = "Energy", From = From, To = To, Amount = 17.94m, Units = 415.2m, UnitRate = 4.321m },
            new StatementLine { Position = 2, Kind = ChargeKind.Payment, Description = "Payment", From = To, To = To, Amount = -150m }
        ]
    };

    private static async Task<Account> AddAccountAsync(AppDbContext db, params Statement[] statements)
    {
        var account = new Account { Supplier = Supplier.BritishGas, Statements = statements.ToList() };
        db.Accounts.Add(account);
        await db.SaveChangesAsync();
        return account;
    }

    [DatabaseFact]
    public async Task Accounts_and_uploads_belong_to_the_signed_in_user_and_others_see_none_of_it()
    {
        await using (var db = Db())
        {
            var account = await AddAccountAsync(db, NewStatement());
            db.StatementUploads.Add(new StatementUpload { FileName = "s.pdf", Pdf = [1] });
            await db.SaveChangesAsync();
            Assert.Equal(UserId, account.UserId);
        }

        await using var other = TestDatabase.As(NewUser());
        Assert.False(await other.Accounts.AnyAsync());
        Assert.False(await other.Statements.AnyAsync());
        Assert.False(await other.StatementLines.AnyAsync());
        Assert.False(await other.StatementUploads.AnyAsync());
        Assert.Equal(0, await other.Statements.ExecuteDeleteAsync());
        Assert.Equal(0, await other.StatementUploads.ExecuteDeleteAsync());
    }

    [DatabaseFact]
    public async Task An_account_has_one_statement_per_date_and_period()
    {
        await using var db = Db();
        var account = await AddAccountAsync(db, NewStatement());
        account.Statements.Add(NewStatement());

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [DatabaseFact]
    public async Task A_user_has_one_account_per_supplier()
    {
        await using var db = Db();
        await AddAccountAsync(db);
        db.Accounts.Add(new Account { Supplier = Supplier.BritishGas });

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [DatabaseFact]
    public async Task Deleting_a_statement_deletes_its_lines_but_an_account_with_statements_cant_be_deleted()
    {
        int accountId;
        await using (var db = Db()) accountId = (await AddAccountAsync(db, NewStatement(), NewStatement(Dated.AddDays(1)))).Id;

        await using var check = Db();
        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => check.Accounts.Where(a => a.Id == accountId).ExecuteDeleteAsync());
        var first = await check.Statements.OrderBy(s => s.StatementDate).Select(s => s.Id).FirstAsync();
        await check.Statements.Where(s => s.Id == first).ExecuteDeleteAsync();
        Assert.Equal(2, await check.StatementLines.CountAsync());
        Assert.False(await check.StatementLines.AnyAsync(l => l.StatementId == first));
    }

    [DatabaseFact]
    public async Task A_statements_tariffs_and_vat_are_the_users_and_go_with_it()
    {
        await using (var db = Db())
        {
            var statement = NewStatement();
            statement.Tariffs.Add(new StatementTariffEntry { Utility = UtilityType.Gas, Name = "Example", Ends = To, ExitFee = 75m });
            statement.VatRates.Add(new StatementVatRate { Rate = 5m, Amount = 1.23m });
            statement.VatChanges.Add(new StatementVatChange { Utility = UtilityType.Electricity, On = From, Rate = 0m });
            await AddAccountAsync(db, statement);
        }

        await using (var other = TestDatabase.As(NewUser()))
        {
            Assert.False(await other.StatementTariffs.AnyAsync());
            Assert.False(await other.StatementVatRates.AnyAsync());
            Assert.False(await other.StatementVatChanges.AnyAsync());
        }

        await using var check = Db();
        Assert.Equal((75m, 5m, 0m), (await check.StatementTariffs.Select(t => t.ExitFee).SingleAsync(),
            await check.StatementVatRates.Select(v => v.Rate).SingleAsync(), await check.StatementVatChanges.Select(v => v.Rate).SingleAsync()));
        await check.Statements.ExecuteDeleteAsync();
        Assert.False(await check.StatementTariffs.AnyAsync());
        Assert.False(await check.StatementVatRates.AnyAsync());
        Assert.False(await check.StatementVatChanges.AnyAsync());
    }

    [DatabaseFact]
    public async Task Entered_rates_and_tariffs_are_the_users_one_rate_per_kind_and_date_and_keep_their_account()
    {
        int accountId;
        await using (var db = Db())
        {
            accountId = (await AddAccountAsync(db)).Id;
            db.EnteredRates.Add(new EnteredRate { AccountId = accountId, Utility = UtilityType.Gas, Kind = RateKind.UnitRate, From = From, Value = 4.567m });
            db.EnteredTariffs.Add(new EnteredTariff { AccountId = accountId, Utility = UtilityType.Gas, Name = "Example", StartsOn = From, ExitFee = 75m });
            await db.SaveChangesAsync();
        }

        await using (var other = TestDatabase.As(NewUser()))
        {
            Assert.False(await other.EnteredRates.AnyAsync());
            Assert.False(await other.EnteredTariffs.AnyAsync());
        }

        await using var check = Db();
        Assert.Equal(4.567m, await check.EnteredRates.Select(r => r.Value).SingleAsync());
        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => check.Accounts.Where(a => a.Id == accountId).ExecuteDeleteAsync());
        check.EnteredRates.Add(new EnteredRate { AccountId = accountId, Utility = UtilityType.Gas, Kind = RateKind.UnitRate, From = From, Value = 5m });
        await Assert.ThrowsAsync<DbUpdateException>(() => check.SaveChangesAsync());
    }

    [DatabaseFact]
    public async Task Lines_keep_their_kinds_utilities_and_figures()
    {
        await using (var db = Db()) await AddAccountAsync(db, NewStatement());

        await using var check = Db();
        var lines = await check.StatementLines.OrderBy(l => l.Position).ToListAsync();
        Assert.Equal([(UtilityType.Gas, ChargeKind.Usage, 17.94m, 415.2m, 4.321m), (null, ChargeKind.Payment, -150m, null, null)],
            lines.Select(l => (l.Utility, l.Kind, l.Amount, l.Units, l.UnitRate)));
        Assert.Equal(1.23m, (await check.Statements.SingleAsync()).Vat);
    }
}
