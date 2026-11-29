using System.Net;
using System.Text.RegularExpressions;
using GreenHedges.HomeServer.Utilities.Models;
using GreenHedges.HomeServer.Utilities.Tests.Infrastructure;
using static GreenHedges.HomeServer.Utilities.Tests.Infrastructure.TestStatement;

namespace GreenHedges.HomeServer.Utilities.Tests.Pages;

/// <summary>Costs on the Electricity and Gas pages and the dashboard (made-up statements and readings).</summary>
public class CostsPagesTests(AppFactory app) : DatabaseTest, IClassFixture<AppFactory>
{
    private static DateOnly D(int month, int day) => new(2030, month, day);

    private static string Squash(string html) =>
        Regex.Replace(Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", " ")), @"\s+", " "), @" ([.,:)])", "$1").Trim();

    private static List<string> MonthRows(PageResponse page) =>
        Regex.Matches(Regex.Match(page.Html, "<table[^>]*data-months.*?</table>", RegexOptions.Singleline).Value, "<tr[^>]*>(.*?)</tr>", RegexOptions.Singleline)
            .Select(m => Squash(m.Groups[1].Value)).Skip(1).ToList();

    private static string Since(PageResponse page) => Squash(Regex.Match(page.Html, "<[^>]*data-since.*?</(p|div)>", RegexOptions.Singleline).Value);

    /// <summary>
    /// The made-up statement (electricity 300 kWh at 20.5p read 5 March to 4 April, standing charge 50p a day 6 March to
    /// 4 April, £0.65 of credits, VAT 5%) and electricity readings that agree with it.
    /// </summary>
    private async Task<PageClient> StatementAndReadingsAsync(params (DateOnly Date, decimal Value)[] more)
    {
        var client = app.ClientFor(UserId);
        await client.PostFilesAsync("/Bills/Import?handler=Upload", await client.GetAsync("/Bills/Import"), "uploads", [("march.pdf", Pdf(Statement2024()))]);
        await client.PostFormAsync("/Bills/Import?handler=Import", await client.GetAsync("/Bills/Import"));
        await using var db = Db();
        await TestData.AddMeterAsync(db, UtilityType.Electricity, readings: [(D(3, 5), 5000m), (D(4, 4), 5300m), .. more]);
        return client;
    }

    [DatabaseFact]
    public async Task A_utilitys_page_shows_each_months_billed_and_calculated_cost_and_the_difference_over_the_days_both_cover()
    {
        var page = await (await StatementAndReadingsAsync()).GetAsync("/Electricity");

        Assert.Equal(HttpStatusCode.OK, page.Status);
        // Billed is for the days the statements bill energy for. April: 1 to 3 April, 3 days of energy (£6.15) and of
        // standing charge (£1.50), with VAT; calculated the same, 10 kWh a day at 20.5p and 50p a day. March: 27 days
        // billed, 26 calculated (no standing charge rate for 5 March: the statement's starts on the 6th), so it compares 26.
        Assert.Equal(
        [
            "Apr 2030 part 30 £8.03 £8.03 £0.00",
            "Mar 2030 part 260 £71.77 −£0.68 £69.62 £0.00"
        ], MonthRows(page));
    }

    [DatabaseFact]
    public async Task Since_the_last_statement_needs_a_rate_until_one_is_entered()
    {
        var client = await StatementAndReadingsAsync((D(4, 14), 5400m));

        Assert.Equal("Since the last statement (4 Apr 2030 to 13 Apr 2030, 10 days): needs a rate from 4 Apr 2030: enter one.",
            Since(await client.GetAsync("/Electricity")));

        var tariffs = await client.GetAsync("/Tariffs");
        await client.PostFormAsync("/Tariffs?handler=AddRate", tariffs,
            new() { ["NewRate.Utility"] = "Electricity", ["NewRate.Kind"] = "UnitRate", ["NewRate.From"] = "2030-04-04", ["NewRate.Value"] = "22" });

        // The statement's standing charge covers 4 April, its last day; there's none after.
        Assert.Contains("needs a rate from 5 Apr 2030", Since(await client.GetAsync("/Electricity")));

        await client.PostFormAsync("/Tariffs?handler=AddRate", await client.GetAsync("/Tariffs"),
            new() { ["NewRate.Utility"] = "Electricity", ["NewRate.Kind"] = "StandingCharge", ["NewRate.From"] = "2030-04-05", ["NewRate.Value"] = "50" });

        // 10 days of 10 kWh at 22p plus 50p a day, with 5% VAT: £28.35.
        Assert.Equal("Since the last statement (4 Apr 2030 to 13 Apr 2030, 10 days): £28.35 including VAT, for 100 kWh.",
            Since(await client.GetAsync("/Electricity")));
        Assert.Contains("Since the last statement: £28.35 (10 days)", Squash((await client.GetAsync("/")).Html));
    }

    [DatabaseFact]
    public async Task The_water_page_shows_its_costs_in_m3_with_no_vat()
    {
        var client = app.ClientFor(UserId);
        // The made-up water statement's reads: 1000 on 2 November 2030, 1060 on 2 May 2031.
        await using (var db = Db())
            await TestData.AddMeterAsync(db, UtilityType.Water, readings: [(new DateOnly(2030, 11, 2), 1000m), (new DateOnly(2031, 5, 2), 1060m)]);
        await client.PostFilesAsync("/Bills/Import?handler=Upload", await client.GetAsync("/Bills/Import"), "uploads",
            [("water.pdf", TestWaterStatement.Pdf(TestWaterStatement.AprilSpanning()))]);
        await client.PostFormAsync("/Bills/Import?handler=Import", await client.GetAsync("/Bills/Import"));

        var page = await client.GetAsync("/Water");

        Assert.Contains("data-costs", page.Html);
        Assert.Contains("Water has no VAT.", Squash(page.Html));
        Assert.Contains("<th class=\"text-end\">m³</th>", page.Text);   // decoded: the ³ is an HTML entity
        // Only April has standing charges (the statement's are for 1 April on), so only April is calculated and compared.
        var april = MonthRows(page).Single(r => r.StartsWith("Apr 2031"));
        Assert.Matches(@"^Apr 2031 10 £\d+\.\d\d £\d+\.\d\d (−?£0\.0[0-2])$", april);
    }

    [DatabaseFact]
    public async Task Without_statements_or_for_water_theres_no_costs_section()
    {
        var client = app.ClientFor(UserId);
        await using (var db = Db()) await TestData.AddMeterAsync(db, UtilityType.Electricity, readings: [(D(3, 5), 5000m), (D(4, 4), 5300m)]);

        Assert.DoesNotContain("data-costs", (await client.GetAsync("/Electricity")).Html);
        await ImportStatementAsync(client);
        Assert.DoesNotContain("data-costs", (await client.GetAsync("/Water")).Html);
        Assert.Contains("data-costs", (await client.GetAsync("/Gas")).Html);
    }

    private static async Task ImportStatementAsync(PageClient client)
    {
        await client.PostFilesAsync("/Bills/Import?handler=Upload", await client.GetAsync("/Bills/Import"), "uploads", [("march.pdf", Pdf(Statement2024()))]);
        await client.PostFormAsync("/Bills/Import?handler=Import", await client.GetAsync("/Bills/Import"));
    }
}
