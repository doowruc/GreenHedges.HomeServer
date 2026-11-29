using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using GreenHedges.HomeServer.Utilities.Models;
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
        Assert.Equal(["Example Fixed v1 5 Mar 2030 to 4 Apr 2030 (1 statement) 31 Dec 2030 £75.00"], Rows(page, UtilityType.Gas, "tariffs"));
        Assert.Equal(["5 Mar 2030 3 Apr 2030 4.321"], Rows(page, UtilityType.Gas, "unit-rates"));        // read to read
        Assert.Equal(["6 Mar 2030 4 Apr 2030 25.123"], Rows(page, UtilityType.Gas, "standing-charges"));  // both ends
        Assert.Equal(["5 Mar 2030 now 5"], Rows(page, UtilityType.Gas, "vat"));
        Assert.Equal(["5 Mar 2030 3 Apr 2030 39.397"], Rows(page, UtilityType.Gas, "calorific-values"));
        Assert.Equal(["Example Fixed v2 5 Mar 2030 to 4 Apr 2030 (1 statement) 30 Nov 2030 £60.00"], Rows(page, UtilityType.Electricity, "tariffs"));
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
}
