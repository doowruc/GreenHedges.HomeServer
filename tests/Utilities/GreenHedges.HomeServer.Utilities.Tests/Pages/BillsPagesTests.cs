using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using GreenHedges.HomeServer.Utilities.Models;
using GreenHedges.HomeServer.Utilities.Services.Bills;
using GreenHedges.HomeServer.Utilities.Services.Statements;
using GreenHedges.HomeServer.Utilities.Tests.Infrastructure;
using static GreenHedges.HomeServer.Utilities.Tests.Infrastructure.TestStatement;

namespace GreenHedges.HomeServer.Utilities.Tests.Pages;

/// <summary>Importing statements (upload, preview, import), and the Bills pages. Made-up statements, as PDFs.</summary>
public class BillsPagesTests(AppFactory app) : DatabaseTest, IClassFixture<AppFactory>
{
    /// <summary>The made-up statement before 2026: gas £25.48, electricity £75.85, VAT £5.07, paid £150.</summary>
    private static readonly byte[] March = Pdf(Statement2024());

    /// <summary>The made-up statement from 2026, as the next month's: gas £13.48, electricity £76.10, VAT £4.48.</summary>
    private static readonly byte[] April = Pdf(Dated(Statement2026(), "5 May 2030", "5 Apr 2030 - 4 May 2030"));

    private static async Task<PageResponse> UploadAsync(PageClient client, params (string Name, byte[] Bytes)[] files)
    {
        var uploaded = await client.PostFilesAsync("/Bills/Import?handler=Upload", await client.GetAsync("/Bills/Import"), "uploads", files);
        Assert.Equal((HttpStatusCode.Redirect, "/Bills/Import"), (uploaded.Status, uploaded.Location));
        return await client.GetAsync("/Bills/Import");
    }

    private static async Task<PageResponse> ImportAsync(PageClient client, PageResponse preview) =>
        await client.PostFormAsync("/Bills/Import?handler=Import", preview);

    /// <summary>An upload's card in the preview, as text.</summary>
    private static string Card(PageResponse page, string fileName) =>
        Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(
            Regex.Match(page.Html, $"data-upload=\"{Regex.Escape(fileName)}\".*?</div></div>", RegexOptions.Singleline).Value, "<[^>]+>", " ")), @"\s+", " ");

    private static string Squash(string html) => Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", " ")), @"\s+", " ");

    [DatabaseFact]
    public async Task The_preview_says_what_each_file_would_do_and_saves_no_statements()
    {
        var page = await UploadAsync(app.ClientFor(UserId), ("march.pdf", March), ("april.pdf", April), ("again.pdf", March), ("notes.txt", "hello"u8.ToArray()));

        Assert.DoesNotContain("alert-danger", page.Html);   // no page error: a file that can't be imported says why on its card
        Assert.Contains("4 files uploaded; 2 to import.", Squash(page.Html));
        var march = Card(page, "march.pdf");
        Assert.Contains("Statement of 5 Apr 2030, 5 Mar 2030 to 4 Apr 2030 To import", march);
        Assert.Contains("Electricity: £75.85 excluding VAT, in 4 lines.", march);
        Assert.Contains("Gas: £25.48 excluding VAT, in 2 lines.", march);
        Assert.Contains("VAT: £5.07.", march);
        Assert.Contains("1 payment (and refunds): £150.00 paid.", march);
        Assert.Contains("Same as another file", Card(page, "again.pdf"));
        Assert.Contains("Can't import", Card(page, "notes.txt"));
        Assert.Contains("It isn't a PDF that can be read.", Card(page, "notes.txt"));

        await using var db = Db();
        Assert.False(await db.Statements.AnyAsync());
        Assert.Equal(4, await db.StatementUploads.CountAsync());
    }

    [DatabaseFact]
    public async Task Importing_saves_the_new_statements_with_their_lines_and_PDFs_makes_the_account_and_forgets_the_uploads()
    {
        var client = app.ClientFor(UserId);

        var imported = await ImportAsync(client, await UploadAsync(client, ("march.pdf", March), ("april.pdf", April), ("notes.txt", "hello"u8.ToArray())));

        Assert.Equal((HttpStatusCode.Redirect, "/Bills"), (imported.Status, imported.Location));
        Assert.Contains("Imported 2 statements; 1 couldn't be imported.", (await client.GetAsync("/Bills")).Text);
        await using var db = Db();
        Assert.Equal(Supplier.BritishGas, (await db.Accounts.SingleAsync()).Supplier);
        var statements = await db.Statements.Include(s => s.Lines).OrderBy(s => s.StatementDate).ToListAsync();
        Assert.Equal([(new DateOnly(2030, 4, 5), "march.pdf", 5.07m, 7), (new DateOnly(2030, 5, 5), "april.pdf", 4.48m, 8)],
            statements.Select(s => (s.StatementDate, s.FileName, s.Vat, s.Lines.Count)));
        Assert.Equal(March, statements[0].Pdf);
        Assert.Equal(Enumerable.Range(1, 7), statements[0].Lines.OrderBy(l => l.Position).Select(l => l.Position));
        var gasEnergy = statements[0].Lines.Single(l => l is { Utility: UtilityType.Gas, Kind: ChargeKind.Usage });
        Assert.Equal((415.2m, 4.321m, 37.1m, 39.4m, 1000.0m, ReadKind.Actual, 1037.1m, ReadKind.Estimated),
            (gasEnergy.Units, gasEnergy.UnitRate, gasEnergy.GasUnits, gasEnergy.PrintedCalorificValue,
             gasEnergy.StartRead, gasEnergy.StartReadKind, gasEnergy.EndRead, gasEnergy.EndReadKind));
        Assert.False(await db.StatementUploads.AnyAsync());
    }

    [DatabaseFact]
    public async Task The_bills_list_adds_up_each_statement_newest_first_with_its_total_a_week()
    {
        var client = app.ClientFor(UserId);
        await ImportAsync(client, await UploadAsync(client, ("march.pdf", March), ("april.pdf", April)));

        var list = await client.GetAsync("/Bills");

        var rows = Regex.Matches(list.Html, "<tr>(.*?)</tr>", RegexOptions.Singleline).Select(m => Squash(m.Groups[1].Value).Trim()).Skip(1).ToList();
        Assert.Equal(
        [
            "5 May 2030 British Gas 5 Apr 2030 to 4 May 2030 £76.10 £13.48 £4.48 £94.06 £22.70 £150.00",
            "5 Apr 2030 British Gas 5 Mar 2030 to 4 Apr 2030 £75.85 £25.48 £5.07 £106.40 £24.83 £150.00"
        ], rows);
    }

    [DatabaseFact]
    public async Task A_statement_with_no_payments_is_listed_with_nothing_paid()
    {
        var client = app.ClientFor(UserId);
        await ImportAsync(client, await UploadAsync(client, ("march.pdf", Pdf(Lines(Header(), Gas2024, Electricity2024, Totals2024)))));

        var list = await client.GetAsync("/Bills");

        Assert.Equal(HttpStatusCode.OK, list.Status);
        var row = Regex.Matches(list.Html, "<tr>(.*?)</tr>", RegexOptions.Singleline).Select(m => Squash(m.Groups[1].Value).Trim()).Last();
        Assert.Equal("5 Apr 2030 British Gas 5 Mar 2030 to 4 Apr 2030 £75.85 £25.48 £5.07 £106.40 £24.83", row);
    }

    [DatabaseFact]
    public async Task Importing_the_same_statements_again_leaves_them_alone()
    {
        var client = app.ClientFor(UserId);
        await ImportAsync(client, await UploadAsync(client, ("march.pdf", March)));

        var preview = await UploadAsync(client, ("march again.pdf", March), ("april.pdf", April));
        Assert.Contains("Already here", Card(preview, "march again.pdf"));
        await ImportAsync(client, preview);

        Assert.Contains("Imported 1 statement; 1 was already here.", (await client.GetAsync("/Bills")).Text);
        await using var db = Db();
        Assert.Equal(2, await db.Statements.CountAsync());
    }

    [DatabaseFact]
    public async Task A_new_upload_replaces_one_left_over_and_cancelling_forgets_it()
    {
        var client = app.ClientFor(UserId);
        await UploadAsync(client, ("march.pdf", March));
        var preview = await UploadAsync(client, ("april.pdf", April));
        Assert.DoesNotContain("march.pdf", preview.Html);

        var cancelled = await client.PostFormAsync("/Bills/Import?handler=Cancel", preview);

        Assert.Equal((HttpStatusCode.Redirect, "/Bills"), (cancelled.Status, cancelled.Location));
        await using var db = Db();
        Assert.False(await db.StatementUploads.AnyAsync());
        Assert.False(await db.Statements.AnyAsync());
    }

    [DatabaseFact]
    public async Task Importing_with_nothing_waiting_says_so()
    {
        var client = app.ClientFor(UserId);
        var preview = await UploadAsync(client, ("march.pdf", March));
        await ImportAsync(client, preview);

        var again = await ImportAsync(client, preview);   // the same form, submitted twice

        Assert.Equal(HttpStatusCode.OK, again.Status);
        Assert.Contains("There's nothing waiting to be imported", again.Errors);
        await using var db = Db();
        Assert.Equal(1, await db.Statements.CountAsync());
    }

    [DatabaseFact]
    public async Task Uploading_nothing_asks_for_files()
    {
        var client = app.ClientFor(UserId);

        var page = await client.PostFilesAsync("/Bills/Import?handler=Upload", await client.GetAsync("/Bills/Import"), "uploads", []);

        Assert.Contains("Choose one or more statements (PDFs) to import.", page.Errors);
    }

    [DatabaseFact]
    public async Task The_preview_sets_the_statements_meter_reads_against_the_readings_here()
    {
        // The made-up statement's electricity reads: initial 5000.0 on 5 Mar, actual 5300.0 on 4 Apr.
        await using (var db = Db())
            await TestData.AddMeterAsync(db, UtilityType.Electricity, readings: [(new DateOnly(2030, 3, 5), 5000m), (new DateOnly(2030, 4, 4), 5301.5m)]);

        var card = Card(await UploadAsync(app.ClientFor(UserId), ("march.pdf", March)), "march.pdf");

        Assert.Contains("1 meter read matches the readings here.", card);
        Assert.Contains("Electricity: its actual read of 5,300 on 4 Apr 2030 differs from the reading here, 5,301.5.", card);
        Assert.Contains("Gas: its actual read of 1,000 on 5 Mar 2030 has no reading here that day.", card);
        Assert.DoesNotContain("estimated", card);
    }

    [DatabaseFact]
    public async Task A_statements_page_shows_its_lines_by_fuel_and_its_totals_and_its_PDF_can_be_downloaded()
    {
        var client = app.ClientFor(UserId);
        await ImportAsync(client, await UploadAsync(client, ("march.pdf", March)));
        var id = await IdOfAsync(new DateOnly(2030, 4, 5));

        var page = await client.GetAsync($"/Bills/{id}");

        var text = Squash(page.Html);
        Assert.Contains("British Gas, covering 5 Mar 2030 to 4 Apr 2030. From march.pdf.", text);
        Assert.Contains("5 Mar 2030 to 4 Apr 2030 415.2 kWh at 4.321p per kWh 415.2 kWh at 4.321p; 37.1 m³ at a calorific value of 39.4 (39.397 used) Reads: 1,000 (actual, 5 Mar 2030) to 1,037.1 (estimated, 4 Apr 2030) £17.94", text);
        Assert.Contains("6 Mar 2030 to 4 Apr 2030 Standing charge 30 days at 25.123p £7.54", text);
        Assert.Contains("10 Mar 2030 Peak Save Sunday Credit −£0.40", text);
        Assert.Contains("Total excluding VAT £25.48", text);
        Assert.Contains("1 Apr 2030 Payment −£150.00", text);
        Assert.Contains("Charges, excluding VAT £101.33 VAT £5.07 Total £106.40", text);

        var pdf = await client.GetResponseAsync($"/Bills/{id}?handler=Pdf");
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
        Assert.Equal(March, await pdf.Content.ReadAsByteArrayAsync());
    }

    [DatabaseFact]
    public async Task Deleting_a_statement_deletes_its_lines_and_it_can_be_imported_again()
    {
        var client = app.ClientFor(UserId);
        await ImportAsync(client, await UploadAsync(client, ("march.pdf", March)));
        var id = await IdOfAsync(new DateOnly(2030, 4, 5));

        var confirm = await client.GetAsync($"/Bills/Delete/{id}");
        Assert.Contains("the statement of 5 Apr 2030, covering 5 Mar 2030 to 4 Apr 2030", confirm.Text);
        var deleted = await client.PostFormAsync($"/Bills/Delete/{id}", confirm);

        Assert.Equal((HttpStatusCode.Redirect, "/Bills"), (deleted.Status, deleted.Location));
        await using (var db = Db())
        {
            Assert.False(await db.Statements.AnyAsync());
            Assert.False(await db.StatementLines.AnyAsync());
        }
        Assert.Contains("To import", Card(await UploadAsync(client, ("march.pdf", March)), "march.pdf"));
    }

    [DatabaseFact]
    public async Task Another_users_statements_cant_be_seen_downloaded_or_deleted()
    {
        var client = app.ClientFor(UserId);
        await ImportAsync(client, await UploadAsync(client, ("march.pdf", March)));
        var id = await IdOfAsync(new DateOnly(2030, 4, 5));
        var other = app.ClientFor(NewUser());

        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/Bills/{id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetResponseAsync($"/Bills/{id}?handler=Pdf")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/Bills/Delete/{id}")).Status);
        Assert.DoesNotContain("5 Apr 2030", (await other.GetAsync("/Bills")).Text);
        Assert.Contains("No statements yet", (await other.GetAsync("/Bills")).Text);
        await other.PostFormAsync($"/Bills/Delete/{id}", await other.GetAsync("/Bills"));

        await using var db = Db();
        Assert.True(await db.Statements.AnyAsync(s => s.Id == id));
    }

    private async Task<int> IdOfAsync(DateOnly statementDate)
    {
        await using var db = Db();
        return await db.Statements.Where(s => s.StatementDate == statementDate).Select(s => s.Id).SingleAsync();
    }

    [DatabaseFact]
    public async Task Water_statements_import_beside_energy_ones_with_a_column_and_a_section_per_service()
    {
        var client = app.ClientFor(UserId);
        await using (var db = Db())
            // The made-up water statement's reads: 1000 (calculated) on 2 Nov 2030, 1060 on 2 May 2031, printed whole.
            await TestData.AddMeterAsync(db, UtilityType.Water, readings: [(new DateOnly(2031, 5, 2), 1060.4m)]);

        var preview = await UploadAsync(client, ("march.pdf", March), ("water.pdf", TestWaterStatement.Pdf(TestWaterStatement.AprilSpanning())));

        var water = Card(preview, "water.pdf");
        Assert.Contains("Statement of 10 May 2031, 2 Nov 2030 to 2 May 2031 To import", water);
        Assert.Contains("South East Water, from water.pdf.", water);
        Assert.Contains("Water: £390.31 excluding VAT, in 6 lines.", water);
        Assert.DoesNotContain("VAT:", water);
        Assert.Contains("1 meter read matches the readings here.", water);   // 1060.4 here, 1060 printed whole
        await ImportAsync(client, preview);

        var list = await client.GetAsync("/Bills");
        var rows = Regex.Matches(list.Html, "<tr>(.*?)</tr>", RegexOptions.Singleline).Select(m => Squash(m.Groups[1].Value).Trim()).ToList();
        Assert.Equal("Statement Covering Electricity Gas Water VAT Total Per week Paid", rows[0]);
        Assert.Equal("10 May 2031 South East Water 2 Nov 2030 to 2 May 2031 £390.31 £0.00 £390.31 £15.09 £120.00", rows[1]);
        Assert.Equal("5 Apr 2030 British Gas 5 Mar 2030 to 4 Apr 2030 £75.85 £25.48 £5.07 £106.40 £24.83 £150.00", rows[2]);

        await using var check = Db();
        var id = await check.Statements.Where(s => s.Account!.Supplier == Supplier.SouthEastWater).Select(s => s.Id).SingleAsync();
        Assert.Equal(92.5m, await check.Statements.Where(s => s.Id == id).Select(s => s.ReturnToSewer).SingleAsync());
        Assert.Equal(2, await check.Accounts.CountAsync());
        var page = Squash((await client.GetAsync($"/Bills/{id}")).Html);
        Assert.Contains("Water: tap water", page);
        Assert.Contains("Water: waste water", page);
        // With the page's text in the message when it fails: xUnit cuts a long string short.
        foreach (var expected in new[]
        {
            "2 Nov 2030 to 1 Apr 2031 Usage charge 49.72 m³ at 229.48p Reads: 1,000 (estimated, 2 Nov 2030) £114.10",
            // On Linux, en-GB abbreviates September "Sept" ("Sep" on macOS): the app's own format, not a hard-coded one.
            $"{BillsFormat.Dates(new DateOnly(2031, 4, 1), new DateOnly(2031, 9, 30))} Standing charge 183 days at 16.393p £30.00",
            "Charges, excluding VAT £390.31 VAT £0.00 Total £390.31"
        })
            Assert.True(page.Contains(expected, StringComparison.Ordinal), $"Not found: \"{expected}\" in: {page[page.IndexOf("Water:", StringComparison.Ordinal)..]}");
    }
}
