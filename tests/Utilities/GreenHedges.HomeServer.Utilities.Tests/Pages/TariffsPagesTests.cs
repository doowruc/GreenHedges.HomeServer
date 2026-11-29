using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using GreenHedges.HomeServer.Utilities.Models;
using GreenHedges.HomeServer.Utilities.Services.Statements;
using GreenHedges.HomeServer.Utilities.Services.Bills;
using GreenHedges.HomeServer.Utilities.Tests.Infrastructure;
using static GreenHedges.HomeServer.Utilities.Tests.Infrastructure.TestStatement;

namespace GreenHedges.HomeServer.Utilities.Tests.Pages;

/// <summary>The Tariffs page: rates worked out from imported statements (made up), and reading statements again.</summary>
public class TariffsPagesTests(AppFactory app) : DatabaseTest, IClassFixture<AppFactory>
{
    private static async Task ImportAsync(PageClient client, params (string Name, byte[] Bytes)[] files)
    {
        await client.PostFilesAsync("/Bills/Import?handler=Upload", await client.GetAsync("/Bills/Import"), "uploads", files);
        var imported = await client.PostFormAsync("/Bills/Import?handler=Import", await client.GetAsync("/Bills/Import"));
        Assert.Equal((HttpStatusCode.Redirect, "/Bills"), (imported.Status, imported.Location));
    }

    private static string Squash(string html) => Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", " ")), @"\s+", " ").Trim();

    /// <summary>A utility's card, as text.</summary>
    private static string Card(PageResponse page, UtilityType utility) =>
        Squash(Regex.Match(page.Html, $"data-utility=\"{utility}\".*?(?=data-utility=|</main>|$)", RegexOptions.Singleline).Value);

    /// <summary>The rows of a utility's table, as text.</summary>
    private static List<string> Rows(PageResponse page, UtilityType utility, string table) =>
        Regex.Matches(Regex.Match(Regex.Match(page.Html, $"data-utility=\"{utility}\".*?(?=data-utility=|$)", RegexOptions.Singleline).Value,
                (table == "tariffs" ? "data-tariffs" : $"data-rates=\"{table}\"") + ".*?</table>", RegexOptions.Singleline).Value, "<tbody.*", RegexOptions.Singleline)
            .SelectMany(body => Regex.Matches(body.Value, "<tr[^>]*>(.*?)</tr>", RegexOptions.Singleline).Select(r => Squash(r.Groups[1].Value)))
            .ToList();

    [DatabaseFact]
    public async Task With_no_statements_it_says_where_the_rates_come_from()
    {
        var page = await app.ClientFor(UserId).GetAsync("/Tariffs");

        Assert.Equal(HttpStatusCode.OK, page.Status);
        Assert.Contains("No statements yet: the rates come from them.", page.Text);
    }

    [DatabaseFact]
    public async Task Each_utilitys_tariffs_and_rates_are_worked_out_from_its_statements()
    {
        var client = app.ClientFor(UserId);
        await ImportAsync(client, ("march.pdf", Pdf(Statement2024())));

        var page = await client.GetAsync("/Tariffs");

        Assert.Contains("Worked out from 1 statement", page.Text);
        var gas = Card(page, UtilityType.Gas);
        Assert.Contains("The statements cover 5 Mar 2030 to 4 Apr 2030.", gas);
        Assert.Equal(["Example Fixed v1 On statements covering 5 Mar 2030 to 4 Apr 2030 (1 statement) 31 Dec 2030 £75.00"], Rows(page, UtilityType.Gas, "tariffs"));
        Assert.Equal(["5 Mar 2030 3 Apr 2030 4.321"], Rows(page, UtilityType.Gas, "unit-rates"));        // read to read
        Assert.Equal(["6 Mar 2030 4 Apr 2030 25.123"], Rows(page, UtilityType.Gas, "standing-charges"));  // both ends
        Assert.Equal(["5 Mar 2030 now 5"], Rows(page, UtilityType.Gas, "vat"));
        Assert.Equal(["5 Mar 2030 3 Apr 2030 39.397"], Rows(page, UtilityType.Gas, "calorific-values"));
        Assert.Equal(["Example Fixed v2 On statements covering 5 Mar 2030 to 4 Apr 2030 (1 statement) 30 Nov 2030 £60.00"], Rows(page, UtilityType.Electricity, "tariffs"));
        Assert.Equal(["5 Mar 2030 3 Apr 2030 20.5"], Rows(page, UtilityType.Electricity, "unit-rates"));
        Assert.DoesNotContain("data-gap", page.Html);
        Assert.DoesNotContain("data-without-headers", page.Html);
    }

    [DatabaseFact]
    public async Task A_vat_change_on_a_statement_changes_that_fuels_rate()
    {
        var client = app.ClientFor(UserId);
        await ImportAsync(client, ("march.pdf", Pdf(Statement2024())), ("april.pdf", Pdf(Dated(Statement2026(), "5 May 2030", "5 Apr 2030 - 4 May 2030"))));

        var page = await client.GetAsync("/Tariffs");

        // The 2026 statement charges at 5% and 0% and says electricity changed to 0% on 31 March.
        Assert.Equal(["5 Mar 2030 30 Mar 2030 5", "31 Mar 2030 now 0"], Rows(page, UtilityType.Electricity, "vat"));
        Assert.Equal(["5 Mar 2030 now 5"], Rows(page, UtilityType.Gas, "vat"));
    }

    [DatabaseFact]
    public async Task Days_no_statement_covers_are_shown_as_gaps()
    {
        var client = app.ClientFor(UserId);
        // The same statement as May's: its lines a month later, leaving April uncovered.
        var may = Pdf(Dated(Statement2024(), "5 Jun 2030", "5 May 2030 - 4 Jun 2030").Select(l => l
            .Replace(" Mar 30", " May 30").Replace(" Apr 30", " Jun 30")).ToList());
        await ImportAsync(client, ("march.pdf", Pdf(Statement2024())), ("may.pdf", may));

        var gas = Card(await client.GetAsync("/Tariffs"), UtilityType.Gas);

        Assert.Contains("No unit rate for 4 Apr 2030 to 4 May 2030: probably a statement that hasn't been imported.", gas);
        Assert.Contains("No standing charge for 5 Apr 2030 to 5 May 2030", gas);
    }

    [DatabaseFact]
    public async Task Reading_statements_again_fills_in_tariffs_and_vat_an_older_import_didnt_keep_and_leaves_the_lines()
    {
        var client = app.ClientFor(UserId);
        await ImportAsync(client, ("march.pdf", Pdf(Statement2024())));
        await using (var db = Db())
        {
            // As a statement imported before step 8 has them.
            await db.StatementTariffs.ExecuteDeleteAsync();
            await db.StatementVatRates.ExecuteDeleteAsync();
        }
        var before = await client.GetAsync("/Tariffs");
        Assert.Contains("1 statement was imported before their tariffs and VAT were kept", Squash(before.Html));
        Assert.Empty(Rows(before, UtilityType.Gas, "tariffs"));

        var read = await client.PostFormAsync("/Tariffs?handler=ReadAgain", before);

        Assert.Equal((HttpStatusCode.Redirect, "/Tariffs"), (read.Status, read.Location));
        var after = await client.GetAsync("/Tariffs");
        Assert.Contains("Read 1 statement again.", after.Text);
        Assert.DoesNotContain("data-without-headers", after.Html);
        Assert.Single(Rows(after, UtilityType.Gas, "tariffs"));
        await using var check = Db();
        Assert.Equal((2, 1, 7), (await check.StatementTariffs.CountAsync(), await check.StatementVatRates.CountAsync(), await check.StatementLines.CountAsync()));
    }

    [DatabaseFact]
    public async Task Another_users_statements_arent_used()
    {
        await ImportAsync(app.ClientFor(UserId), ("march.pdf", Pdf(Statement2024())));

        var page = await app.ClientFor(NewUser()).GetAsync("/Tariffs");

        Assert.Contains("No statements yet", page.Text);
    }

    private static async Task<PageResponse> AddRateAsync(PageClient client, UtilityType utility, string kind, string from, string value) =>
        await client.PostFormAsync("/Tariffs?handler=AddRate", await client.GetAsync("/Tariffs"),
            new() { ["NewRate.Utility"] = utility.ToString(), ["NewRate.Kind"] = kind, ["NewRate.From"] = from, ["NewRate.Value"] = value });

    private static async Task<PageResponse> AddTariffAsync(PageClient client, UtilityType utility, string name, string starts, string ends = "", string fee = "") =>
        await client.PostFormAsync("/Tariffs?handler=AddTariff", await client.GetAsync("/Tariffs"),
            new() { ["NewTariff.Utility"] = utility.ToString(), ["NewTariff.Name"] = name, ["NewTariff.StartsOn"] = starts, ["NewTariff.EndsOn"] = ends, ["NewTariff.ExitFee"] = fee });

    /// <summary>The made-up March statement, and May's with April missing.</summary>
    private async Task<PageClient> MarchAndMayAsync()
    {
        var client = app.ClientFor(UserId);
        var may = Pdf(Dated(Statement2024(), "5 Jun 2030", "5 May 2030 - 4 Jun 2030").Select(l => l
            .Replace(" Mar 30", " May 30").Replace(" Apr 30", " Jun 30")).ToList());
        await ImportAsync(client, ("march.pdf", Pdf(Statement2024())), ("may.pdf", may));
        return client;
    }

    [DatabaseFact]
    public async Task An_entered_rate_fills_days_no_statement_covers()
    {
        var client = await MarchAndMayAsync();

        var added = await AddRateAsync(client, UtilityType.Gas, "UnitRate", "2030-04-04", "4.5");

        Assert.Equal((HttpStatusCode.Redirect, "/Tariffs"), (added.Status, added.Location));
        var page = await client.GetAsync("/Tariffs");
        Assert.Contains("Added the gas unit rate from 4 Apr 2030.", page.Text);
        Assert.Equal(["5 Mar 2030 3 Apr 2030 4.321", "4 Apr 2030 4 May 2030 4.5 Entered", "5 May 2030 3 Jun 2030 4.321"],
            Rows(page, UtilityType.Gas, "unit-rates"));
        var gas = Card(page, UtilityType.Gas);
        Assert.Contains("Unit rate of 4.5p from 4 Apr 2030: used for 31 days.", gas);
        Assert.DoesNotContain("No unit rate", gas);
        Assert.Contains("No standing charge for 5 Apr 2030 to 5 May 2030", gas);
        await using var db = Db();
        Assert.Equal((UtilityType.Gas, RateKind.UnitRate, new DateOnly(2030, 4, 4), 4.5m),
            await db.EnteredRates.Select(r => ValueTuple.Create(r.Utility, r.Kind, r.From, r.Value)).SingleAsync());
    }

    [DatabaseFact]
    public async Task An_entered_rate_a_statement_covers_isnt_used_and_a_different_one_is_shown()
    {
        var client = app.ClientFor(UserId);
        await ImportAsync(client, ("march.pdf", Pdf(Statement2024())));

        await AddRateAsync(client, UtilityType.Electricity, "StandingCharge", "2030-03-20", "52");

        var electricity = Card(await client.GetAsync("/Tariffs"), UtilityType.Electricity);
        Assert.Contains("Standing charge of 52p from 20 Mar 2030: not used, as statements cover its days.", electricity);
        Assert.Contains("For 20 Mar 2030 to 4 Apr 2030 a statement says 50p, which is used.", electricity);
    }

    [DatabaseFact]
    public async Task A_rate_is_checked_before_its_added()
    {
        var client = app.ClientFor(UserId);
        await ImportAsync(client, ("march.pdf", Pdf(Statement2024())));
        await AddRateAsync(client, UtilityType.Gas, "UnitRate", "2030-04-04", "4.5");

        Assert.Contains("There's already an entered gas unit rate from that date: edit that one instead.",
            (await AddRateAsync(client, UtilityType.Gas, "UnitRate", "2030-04-04", "4.6")).Errors);
        Assert.Contains("The VAT rate must be between 0 and 100 %.", (await AddRateAsync(client, UtilityType.Gas, "Vat", "2030-04-04", "120")).Errors);
        Assert.Contains("Enter the date it applies from.", (await AddRateAsync(client, UtilityType.Gas, "UnitRate", "", "4.5")).Errors);
        Assert.Contains("Import a statement first", (await AddRateAsync(client, UtilityType.Water, "UnitRate", "2030-04-04", "4.5")).Errors);   // no water account
        await using var db = Db();
        Assert.Equal(1, await db.EnteredRates.CountAsync());
    }

    [DatabaseFact]
    public async Task Rates_cant_be_entered_before_a_statement_has_made_the_account()
    {
        var client = app.ClientFor(UserId);
        var page = await client.GetAsync("/Tariffs");
        Assert.DoesNotContain("data-add-rate", page.Html);

        var refused = await client.PostFormAsync("/Tariffs?handler=AddRate", page,
            new() { ["NewRate.Utility"] = "Gas", ["NewRate.Kind"] = "UnitRate", ["NewRate.From"] = "2030-04-04", ["NewRate.Value"] = "4.5" });

        Assert.Contains("Import a statement first", refused.Errors);
    }

    [DatabaseFact]
    public async Task An_entered_rate_can_be_edited_and_deleted()
    {
        var client = await MarchAndMayAsync();
        await AddRateAsync(client, UtilityType.Gas, "UnitRate", "2030-04-04", "4.5");
        int id;
        await using (var db = Db()) id = await db.EnteredRates.Select(r => r.Id).SingleAsync();

        var edit = await client.GetAsync($"/Tariffs/Rates/{id}");
        Assert.Contains("Edit gas unit rate", edit.Text);
        var saved = await client.PostFormAsync($"/Tariffs/Rates/{id}", edit, new() { ["Rate.Value"] = "4.75" });
        Assert.Equal((HttpStatusCode.Redirect, "/Tariffs"), (saved.Status, saved.Location));
        Assert.Contains("4 Apr 2030 4 May 2030 4.75 Entered", Rows(await client.GetAsync("/Tariffs"), UtilityType.Gas, "unit-rates"));

        var deleted = await client.PostFormAsync($"/Tariffs/Rates/{id}?handler=Delete", await client.GetAsync($"/Tariffs/Rates/{id}"));
        Assert.Equal((HttpStatusCode.Redirect, "/Tariffs"), (deleted.Status, deleted.Location));
        await using var check = Db();
        Assert.False(await check.EnteredRates.AnyAsync());
    }

    [DatabaseFact]
    public async Task A_tariff_can_be_entered_edited_and_deleted()
    {
        var client = app.ClientFor(UserId);
        await ImportAsync(client, ("march.pdf", Pdf(Statement2024())));

        Assert.Contains("It can't end before it starts.", (await AddTariffAsync(client, UtilityType.Electricity, "Example Tracker", "2030-04-05", "2030-04-01")).Errors);
        var added = await AddTariffAsync(client, UtilityType.Electricity, " Example Tracker ", "2030-04-05", "2031-04-04", "75");
        Assert.Equal((HttpStatusCode.Redirect, "/Tariffs"), (added.Status, added.Location));
        var page = await client.GetAsync("/Tariffs");
        Assert.Contains("Example Tracker Entered From 5 Apr 2030 4 Apr 2031 £75.00", Rows(page, UtilityType.Electricity, "tariffs"));

        int id;
        await using (var db = Db()) id = await db.EnteredTariffs.Select(t => t.Id).SingleAsync();
        await client.PostFormAsync($"/Tariffs/Tariff/{id}", await client.GetAsync($"/Tariffs/Tariff/{id}"), new() { ["Tariff.ExitFee"] = "" });
        Assert.Contains("Example Tracker Entered From 5 Apr 2030 4 Apr 2031", Rows(await client.GetAsync("/Tariffs"), UtilityType.Electricity, "tariffs"));

        await client.PostFormAsync($"/Tariffs/Tariff/{id}?handler=Delete", await client.GetAsync($"/Tariffs/Tariff/{id}"));
        await using var check = Db();
        Assert.False(await check.EnteredTariffs.AnyAsync());
    }

    [DatabaseFact]
    public async Task Another_users_entered_rates_and_tariffs_cant_be_seen_or_changed()
    {
        var client = await MarchAndMayAsync();
        await AddRateAsync(client, UtilityType.Gas, "UnitRate", "2030-04-04", "4.5");
        await AddTariffAsync(client, UtilityType.Gas, "Example", "2030-04-04");
        int rateId, tariffId;
        await using (var db = Db())
            (rateId, tariffId) = (await db.EnteredRates.Select(r => r.Id).SingleAsync(), await db.EnteredTariffs.Select(t => t.Id).SingleAsync());
        var other = app.ClientFor(NewUser());

        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/Tariffs/Rates/{rateId}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/Tariffs/Tariff/{tariffId}")).Status);
        var anyForm = await other.GetAsync("/Tariffs");
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostFormAsync($"/Tariffs/Rates/{rateId}?handler=Delete", anyForm)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostFormAsync($"/Tariffs/Tariff/{tariffId}?handler=Delete", anyForm)).Status);

        await using var check = Db();
        Assert.Equal((1, 1), (await check.EnteredRates.CountAsync(), await check.EnteredTariffs.CountAsync()));
    }

    [DatabaseFact]
    public async Task Water_statements_which_have_no_vat_or_tariff_arent_counted_as_imported_without_them()
    {
        var client = app.ClientFor(UserId);
        await ImportAsync(client, ("march.pdf", Pdf(Statement2024())), ("water.pdf", TestWaterStatement.Pdf(TestWaterStatement.AprilSpanning())));

        var page = await client.GetAsync("/Tariffs");

        Assert.Contains("Worked out from 2 statements", page.Text);
        Assert.DoesNotContain("data-without-headers", page.Html);
    }

    /// <summary>A water card's rows, as text.</summary>
    private static List<string> WaterRows(PageResponse page, ChargeService service, string table) =>
        Regex.Matches(Regex.Match(Regex.Match(page.Html, $"data-utility=\"Water\" data-service=\"{service}\".*?(?=data-utility=|$)", RegexOptions.Singleline).Value,
                $"data-rates=\"{table}\".*?</table>", RegexOptions.Singleline).Value, "<tbody.*", RegexOptions.Singleline)
            .SelectMany(body => Regex.Matches(body.Value, "<tr[^>]*>(.*?)</tr>", RegexOptions.Singleline).Select(r => Squash(r.Groups[1].Value)))
            .ToList();

    private static string WaterCard(PageResponse page, ChargeService service) =>
        Squash(Regex.Match(page.Html, $"data-utility=\"Water\" data-service=\"{service}\".*?(?=data-utility=|</main>|$)", RegexOptions.Singleline).Value);

    [DatabaseFact]
    public async Task Water_has_a_card_for_each_service_with_its_rates_carried_on_to_31_March_and_the_waste_water_share()
    {
        var client = app.ClientFor(UserId);
        await ImportAsync(client, ("water.pdf", TestWaterStatement.Pdf(TestWaterStatement.AprilSpanning())));

        var page = await client.GetAsync("/Tariffs");

        Assert.Contains("Water: tap water", WaterCard(page, ChargeService.TapWater));
        Assert.Equal(["2 Nov 2030 31 Mar 2031 229.48", "1 Apr 2031 1 May 2031 265", "2 May 2031 31 Mar 2032 265 Carried on"],
            WaterRows(page, ChargeService.TapWater, "unit-rates"));
        Assert.Equal([$"1 Apr 2031 {BillsFormat.Date(new DateOnly(2031, 9, 30))} 16.393", "1 Oct 2031 31 Mar 2032 16.393 Carried on"],
            WaterRows(page, ChargeService.TapWater, "standing-charges"));
        Assert.Empty(WaterRows(page, ChargeService.TapWater, "vat"));
        var waste = WaterCard(page, ChargeService.WasteWater);
        Assert.Contains("Charged on 92.5% of the water used, as the statements say.", waste);
        Assert.Equal(["2 Nov 2030 31 Mar 2031 300", "1 Apr 2031 1 May 2031 325.97", "2 May 2031 31 Mar 2032 325.97 Carried on"],
            WaterRows(page, ChargeService.WasteWater, "unit-rates"));
        Assert.DoesNotContain("data-gap", page.Html);
    }

    [DatabaseFact]
    public async Task A_water_rate_is_entered_for_a_service_and_a_standing_charge_as_a_years_amount()
    {
        var client = app.ClientFor(UserId);
        await ImportAsync(client, ("water.pdf", TestWaterStatement.Pdf(TestWaterStatement.AprilSpanning())));
        Task<PageResponse> AddWater(string kind, string from, string value, string? service) =>
            client.PostFormAsync("/Tariffs?handler=AddRate", client.GetAsync("/Tariffs").Result, new()
            {
                ["NewRate.Utility"] = "Water", ["NewRate.Service"] = service ?? "", ["NewRate.Kind"] = kind, ["NewRate.From"] = from, ["NewRate.Value"] = value
            });

        Assert.Contains("A water rate is for tap water or waste water.", (await AddWater("UnitRate", "2032-04-01", "280", null)).Errors);
        Assert.Contains("Water has no VAT.", (await AddWater("Vat", "2032-04-01", "0", "TapWater")).Errors);
        var added = await AddWater("StandingCharge", "2032-04-01", "70", "TapWater");
        Assert.Equal((HttpStatusCode.Redirect, "/Tariffs"), (added.Status, added.Location));

        var page = await client.GetAsync("/Tariffs");
        Assert.Contains("Added the water tap water standing charge from 1 Apr 2032.", page.Text);
        var tap = WaterCard(page, ChargeService.TapWater);
        Assert.Contains("Standing charge of £70.00 a year from 1 Apr 2032: used for", tap);
        // £35 over 183 days (1 April to 30 September 2032): 19.126p a day.
        Assert.Contains("1 Apr 2032 now 19.126 Entered", WaterRows(page, ChargeService.TapWater, "standing-charges"));
        Assert.Contains("Standing charge (£ a year)", Squash(Regex.Match(page.Html, "data-add-rate=\"Water-TapWater\".*?</form>", RegexOptions.Singleline).Value));
        Assert.DoesNotContain("VAT rate", Squash(Regex.Match(page.Html, "data-add-rate=\"Water-TapWater\".*?</form>", RegexOptions.Singleline).Value));
        await using var db = Db();
        Assert.Equal((ChargeService.TapWater, 70m), await db.EnteredRates.Select(r => ValueTuple.Create(r.Service!.Value, r.Value)).SingleAsync());
    }
}
