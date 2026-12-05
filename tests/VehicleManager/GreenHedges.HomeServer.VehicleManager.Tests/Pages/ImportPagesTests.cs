using System.Net;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using Microsoft.Extensions.Logging;
using GreenHedges.HomeServer.VehicleManager.Tests.Infrastructure;

namespace GreenHedges.HomeServer.VehicleManager.Tests.Pages;

public class ImportPagesTests(AppFactory app) : DatabaseTest, IClassFixture<AppFactory>
{
    [DatabaseFact]
    public async Task The_upload_page_has_no_error_box_until_there_is_an_error() =>
        Assert.DoesNotContain("alert-danger", (await app.ClientFor(UserId).GetAsync("/Import")).Html);

    [DatabaseFact]
    public async Task An_import_is_logged_with_its_counts()
    {
        int vehicleId;
        await using (var db = Db()) vehicleId = (await TestData.AddVehicleAsync(db)).Id;
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("Car");
        string[] headers = ["Date", "Brand", "Location", "Litres", "Per Litre"];
        for (var c = 0; c < headers.Length; c++) sheet.Cell(1, c + 1).Value = headers[c];
        (sheet.Cell(2, 1).Value, sheet.Cell(2, 2).Value, sheet.Cell(2, 3).Value, sheet.Cell(2, 4).Value, sheet.Cell(2, 5).Value) =
            (new DateTime(2026, 1, 1), "Beta", "Village", 40, 1.5);
        using var file = new MemoryStream();
        workbook.SaveAs(file);

        var client = app.ClientFor(UserId);
        var preview = await client.PostFileAsync("/Import?handler=Upload", await client.GetAsync("/Import"), "Upload", "fuel.xlsx", file.ToArray());
        Assert.Equal(HttpStatusCode.OK, preview.Status);
        var imported = await client.PostFormAsync("/Import?handler=Import", preview, new() { ["VehicleForSheet[0]"] = vehicleId.ToString() });
        Assert.Equal(HttpStatusCode.Redirect, imported.Status);

        // The vehicle's id, not the sheet's name.
        Assert.Contains(app.Logs.Entries, e => e.Level == LogLevel.Information &&
            e.Message == $"{UserId} imported 1 fill-up(s) for vehicle {vehicleId}, 0 already present");
    }
}
