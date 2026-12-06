using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using GreenHedges.HomeServer.VehicleManager.Tests.Infrastructure;

namespace GreenHedges.HomeServer.VehicleManager.Tests.Pages;

public class FuelPagesTests(AppFactory app) : DatabaseTest, IClassFixture<AppFactory>
{
    private async Task<(PageClient Client, int VehicleId)> SeedAsync()
    {
        await using var db = Db();
        var vehicle = await TestData.AddVehicleAsync(db);
        await TestData.AddFillUpAsync(db, vehicle.Id, new DateOnly(2026, 1, 1), ("Beta", "Village"));
        return (app.ClientFor(UserId), vehicle.Id);
    }

    private static Dictionary<string, string> FillUp(int vehicleId, params (string Brand, string Station)[] stops)
    {
        var fields = new Dictionary<string, string>
        {
            ["Entry.VehicleId"] = vehicleId.ToString(), ["Entry.Date"] = "2026-01-05",
            ["Entry.Litres"] = "30", ["Entry.CostPerLitre"] = "1.4"
        };
        for (var i = 0; i < stops.Length; i++)
            (fields[$"Entry.Stops[{i}].Brand"], fields[$"Entry.Stops[{i}].Station"]) = stops[i];
        return fields;
    }

    [DatabaseFact]
    public async Task Add_fill_up_form_starts_blank_and_suggests_stations_by_brand()
    {
        var (client, _) = await SeedAsync();
        await using (var db = Db())
        {
            var vehicle = await TestData.AddVehicleAsync(db, "ZZ99 ZZZ");
            await TestData.AddFillUpAsync(db, vehicle.Id, new DateOnly(2025, 6, 1), ("Beta", "Abbey"), ("Gamma", "Hamlet"));
        }
        var form = await client.GetAsync("/FuelLog/Create");
        Assert.Equal(HttpStatusCode.OK, form.Status);
        // Not pre-filled from the last fill-up (Beta Village).
        Assert.Matches("<input [^>]*name=\"Entry.Stops\\[0\\].Brand\"[^>]*value=\"\"", form.Html);
        Assert.Matches("<input [^>]*name=\"Entry.Stops\\[0\\].Station\"[^>]*value=\"\"", form.Html);
        // Every brand is suggested; stations are listed per brand (lower case) for the script to filter by.
        // The suggestions are a dropdown (typeahead.js), not the browser's own <datalist>.
        Assert.Contains("/js/typeahead.", form.Html);
        Assert.DoesNotContain("<datalist", form.Html);
        Assert.Contains("data-brands=\"[\"Beta\",\"Gamma\"]\"", form.Text);
        Assert.Contains("data-stations-by-brand=\"{\"beta\":[\"Abbey\",\"Village\"],\"gamma\":[\"Hamlet\"]}\"", form.Text);
    }

    [DatabaseFact]
    public async Task Station_is_disabled_until_a_brand_is_entered()
    {
        var (client, _) = await SeedAsync();
        var form = await client.GetAsync("/FuelLog/Create");
        Assert.Matches("<input [^>]*name=\"Entry.Stops\\[0\\].Brand\"", form.Html);
        Assert.DoesNotMatch("<input [^>]*disabled[^>]*name=\"Entry.Stops\\[0\\].Brand\"|name=\"Entry.Stops\\[0\\].Brand\"[^>]*disabled", form.Html);
        Assert.Matches("<input [^>]*name=\"Entry.Stops\\[0\\].Station\"[^>]*disabled=\"disabled\"|<input [^>]*disabled=\"disabled\"[^>]*name=\"Entry.Stops\\[0\\].Station\"", form.Html);
    }

    [DatabaseFact]
    public async Task A_brand_without_a_station_is_rejected()
    {
        var (client, vehicleId) = await SeedAsync();
        var saved = await client.PostFormAsync("/FuelLog/Create", await client.GetAsync("/FuelLog/Create"), FillUp(vehicleId, ("Gamma", "")));
        Assert.Equal(HttpStatusCode.OK, saved.Status);
        Assert.Contains("Enter the station", saved.Errors);
    }

    [DatabaseFact]
    public async Task A_split_fill_up_is_saved_and_listed_in_order()
    {
        var (client, vehicleId) = await SeedAsync();
        // "village" alone: Beta is the only brand with that station, so it's filled in.
        var saved = await client.PostFormAsync("/FuelLog/Create", await client.GetAsync("/FuelLog/Create"),
            FillUp(vehicleId, ("", "village"), ("Gamma", "Hamlet")));
        Assert.Equal(HttpStatusCode.Redirect, saved.Status);

        // Brand and station share one "Fuel Station" column, on the combined log and the vehicle's page,
        // each stop linking to its station's page, opened at the vehicle's fuel type.
        const string link = @"<a href=""/FuelBrands/\d+/Stations/\d+\?fuelType=Unleaded"">";
        foreach (var url in new[] { "/FuelLog", $"/FuelLog?vehicleId={vehicleId}", $"/Vehicles/Details/{vehicleId}" })
        {
            var log = Regex.Replace((await client.GetAsync(url)).Text, @"\s+", " ");
            Assert.Contains("<th>Fuel Station</th>", log);
            Assert.DoesNotContain("<th>Brand</th>", log);
            Assert.Matches($"<td> {link}Beta Village</a> \\+ {link}Gamma Hamlet</a> </td>", log);
            Assert.Matches($"<td> {link}Beta Village</a> </td>", log);   // the seeded single-station fill-up
        }

        var hamlet = PageResponse.Href(Regex.Match((await client.GetAsync("/FuelLog")).Html, "<a [^>]*>Gamma Hamlet</a>").Value)!;
        var station = await client.GetAsync(hamlet);
        Assert.Equal(HttpStatusCode.OK, station.Status);
        Assert.Contains("<h1 class=\"h3 mb-0\">Gamma Hamlet</h1>", station.Html);
    }

    [DatabaseFact]
    public async Task Saving_over_someone_elses_change_shows_a_warning()
    {
        var (client, _) = await SeedAsync();
        var edit = PageResponse.Href(Regex.Match((await client.GetAsync("/FuelLog")).Html, "<a [^>]*title=\"Edit\"[^>]*>").Value)!;
        var tab1 = await client.GetAsync(edit);
        var tab2 = await client.GetAsync(edit);

        var first = await client.PostFormAsync(edit, tab1, new() { ["Entry.Litres"] = "41" });
        Assert.True(first.Status == HttpStatusCode.Redirect, first.Errors);
        var stale = await client.PostFormAsync(edit, tab2, new() { ["Entry.Litres"] = "42" });
        Assert.Equal(HttpStatusCode.OK, stale.Status);
        Assert.Contains("Someone changed this fill-up after you opened it", stale.Text);
        var id = Regex.Match(edit, @"\d+$").Value;
        Assert.Contains(app.Logs.Entries, e => e.Level == LogLevel.Warning &&
            e.Message == $"Edit conflict: FuelEntry {id} was changed by someone else since it was loaded, so the edit wasn't saved");
    }

    [DatabaseFact]
    public async Task The_Fuel_Log_has_Add_fill_up_beside_its_filters_for_the_vehicle_shown()
    {
        var (client, vehicleId) = await SeedAsync();
        static string Button(string html) =>
            Regex.Match(html, @"onchange=""this.form.submit\(\)"">.*?</form>\s*(?:@\*.*?\*@\s*)?(<a [^>]*>.*?</a>)", RegexOptions.Singleline).Groups[1].Value;

        var all = Button((await client.GetAsync("/FuelLog")).Html);
        Assert.Matches(@"^<a class=""btn btn-sm btn-success text-nowrap"" href=""/FuelLog/Create""><i class=""bi bi-fuel-pump me-1""></i>Add fill-up</a>$", all);

        // Filtered to a vehicle, it starts the form with that vehicle.
        var one = Button((await client.GetAsync($"/FuelLog?vehicleId={vehicleId}")).Html);
        Assert.Contains($"href=\"/FuelLog/Create?vehicleId={vehicleId}\"", one);
        var form = await client.GetAsync($"/FuelLog/Create?vehicleId={vehicleId}");
        Assert.Matches($@"<option selected=""selected"" value=""{vehicleId}"">", form.Html);
    }

    [DatabaseFact]
    public async Task Fuel_log_and_fill_up_pages_are_under_FuelLog()
    {
        var (client, _) = await SeedAsync();
        var log = await client.GetAsync("/FuelLog");
        Assert.Equal(HttpStatusCode.OK, log.Status);
        Assert.Contains("<title>Fuel Log ", log.Html);
        Assert.Contains("<h1 class=\"h3 mb-0\">Fuel Log</h1>", log.Html);
        Assert.Matches(@"<a [^>]*href=""/FuelLog/Edit/\d+""", log.Html);
        Assert.Matches(@"<a [^>]*href=""/FuelLog/Delete/\d+""", log.Html);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/FuelLog/Create")).Status);
        var menuBar = Regex.Match(log.Html, "<nav .*?</nav>", RegexOptions.Singleline).Value;
        Assert.DoesNotContain("/FuelLog/Create", menuBar);   // Add fill-up is on the dashboard cards and vehicle pages, not the menu bar
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/Fuel")).Status);          // the old addresses are gone
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/Fuel/Create")).Status);
    }

    [DatabaseFact]
    public async Task Fuel_log_and_vehicle_page_tables_use_DataTables()
    {
        var (client, vehicleId) = await SeedAsync();
        foreach (var url in new[] { "/FuelLog", $"/Vehicles/Details/{vehicleId}" })
        {
            var page = (await client.GetAsync(url)).Html;
            Assert.Contains("/lib/datatables.net/js/dataTables.min.", page);
            Assert.Contains("/lib/datatables.net-bs5/css/dataTables.bootstrap5.min.", page);
            Assert.Matches(@"<script src=""/js/data-table[^""]*\.js""", page);
            Assert.Matches(@"<div class=""card-body py-2"">\s*<div class=""data-table dt-pending"" data-noun=""fill-ups"">", page);   // same padding as the stat cards; first page only until it loads
            Assert.Matches(@"<td data-order=""2026-01-01"">01/01/2026</td>", page);   // dates sort as dates
            Assert.Contains("<th data-orderable=\"false\" data-searchable=\"false\"></th>", page);
        }
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/js/data-table.js")).Status);
    }

    [DatabaseFact]
    public async Task The_vehicle_pages_Add_fill_up_is_on_the_Fuel_tab_beside_the_period_toggle()
    {
        var (client, vehicleId) = await SeedAsync();
        var page = (await client.GetAsync($"/Vehicles/Details/{vehicleId}")).Html;
        var main = page[page.IndexOf("<main", StringComparison.Ordinal)..];   // not the menu bar's own Add fill-up
        var tabs = main.IndexOf("<ul class=\"nav nav-tabs", StringComparison.Ordinal);

        Assert.DoesNotContain("/FuelLog/Create", main[..tabs]);   // gone from the header
        var row = Regex.Match(main, @"<div class=""period-toggle-row d-flex flex-wrap justify-content-between align-items-center gap-2 mb-2"">(.*?)</div>", RegexOptions.Singleline).Groups[1].Value;
        Assert.Contains("aria-label=\"Stats period\"", row);
        Assert.Matches($@"<a class=""btn btn-sm btn-success"" href=""/FuelLog/Create\?vehicleId={vehicleId}""><i class=""bi bi-fuel-pump me-1""></i>Add fill-up</a>\s*$", row);   // last, so right-aligned
        Assert.Contains("<ul class=\"nav nav-pills nav-pills-sm mb-2\" role=\"tablist\" aria-label=\"Stats period\">", row);   // small, like the button
        Assert.True(main.IndexOf("period-toggle-row", StringComparison.Ordinal) > main.IndexOf("id=\"tab-fuel\"", StringComparison.Ordinal));
    }

    [DatabaseFact]
    public async Task The_period_toggle_is_small_everywhere_it_is_used()
    {
        var (client, vehicleId) = await SeedAsync();
        foreach (var url in new[] { "/", $"/Vehicles/Details/{vehicleId}" })
            Assert.Contains("<ul class=\"nav nav-pills nav-pills-sm mb-2\" role=\"tablist\" aria-label=\"Stats period\">", (await client.GetAsync(url)).Html);
        var css = (await client.GetAsync(Regex.Match((await client.GetAsync("/")).Html, @"href=""(/css/site[^""]*\.css)""").Groups[1].Value)).Html;
        Assert.Matches(@"\.nav-pills-sm \.nav-link \{[^}]*padding: \.25rem \.5rem; font-size: \.875rem;", css);   // as .btn-sm
    }

    [DatabaseFact]
    public async Task Vehicle_chart_fills_a_sized_box_rather_than_a_fixed_ratio()
    {
        var (client, vehicleId) = await SeedAsync();
        var page = (await client.GetAsync($"/Vehicles/Details/{vehicleId}")).Html;
        Assert.Contains("<div class=\"chart-box\"><canvas id=\"chart\"></canvas></div>", page);   // no fixed height
        Assert.Contains("maintainAspectRatio: false", page);
    }

    [DatabaseFact]
    public async Task Fuel_log_lists_newest_first_then_by_vehicle()
    {
        var (client, firstVehicleId) = await SeedAsync();   // "Test Car", fill-up on 01/01/2026
        await using (var db = Db())
        {
            // Added second but sorts first by name, on the same date.
            var alpha = new GreenHedges.HomeServer.VehicleManager.Models.Vehicle { OwnerId = db.Vehicles.Single().OwnerId, Make = "Alpha", Model = "Van", RegistrationNumber = "ALPHA 1" };
            db.Vehicles.Add(alpha);
            await db.SaveChangesAsync();
            await TestData.AddFillUpAsync(db, alpha.Id, new DateOnly(2026, 1, 1), ("Beta", "Village"));
            await TestData.AddFillUpAsync(db, firstVehicleId, new DateOnly(2026, 1, 2), ("Beta", "Village"));
        }
        var log = (await client.GetAsync("/FuelLog")).Html;
        var body = Regex.Match(log, "<tbody>.*</tbody>", RegexOptions.Singleline).Value;   // not the footer's sizing rows
        var vehicles = Regex.Matches(body, @"<td data-order=""([\d-]+)"">[^<]*</td>\s*<td><a [^>]*>([^<]+)</a></td>")
            .Select(m => $"{m.Groups[1].Value} {m.Groups[2].Value}").ToList();
        Assert.Equal(["2026-01-02 Test Car", "2026-01-01 Alpha Van", "2026-01-01 Test Car"], vehicles);
        Assert.Contains("<th data-column=\"vehicle\">Vehicle</th>", log);   // how data-table.js finds the column to sort by
        Assert.DoesNotContain("data-column=\"vehicle\"", (await client.GetAsync($"/Vehicles/Details/{firstVehicleId}")).Html);
    }

    [DatabaseFact]
    public async Task Page_size_and_the_pending_row_limit_agree()
    {
        var (client, _) = await SeedAsync();
        var script = (await client.GetAsync("/js/data-table.js")).Html;
        var css = (await client.GetAsync((Regex.Match((await client.GetAsync("/FuelLog")).Html, @"href=""(/css/site[^""]*\.css)""").Groups[1].Value))).Html;
        var pageLength = int.Parse(Regex.Match(script, @"pageLength: (\d+)").Groups[1].Value);
        Assert.Equal(10, pageLength);
        Assert.Contains($".dt-pending .table-data tbody tr:nth-child(n+{pageLength + 1})", css);
    }

    [DatabaseFact]
    public async Task Real_mpg_always_shows_the_difference_from_the_dash()
    {
        var (client, vehicleId) = await SeedAsync();
        await using (var db = Db())
        {
            // 40 litres = 8.799 gallons. 400 miles -> 45.5 real MPG.
            foreach (var (day, dash) in new[] { (2, 48.0m), (3, 45.8m), (4, 45.5m), (5, 45.2m) })
            {
                var e = await TestData.AddFillUpAsync(db, vehicleId, new DateOnly(2026, 2, day), ("Beta", "Village"));
                (e.TripMiles, e.TripAverageMpg) = (400, dash);
            }
            await TestData.AddFillUpAsync(db, vehicleId, new DateOnly(2026, 2, 6), ("Beta", "Village"));   // no trip miles: no Real MPG
            await db.SaveChangesAsync();
        }
        var log = (await client.GetAsync($"/FuelLog?vehicleId={vehicleId}")).Text;
        string RealMpg(string date) => Regex.Replace(
            // The Real MPG cell is the row's second sort-value cell, after £/Litre.
            Regex.Match(log, $@"<td data-order=""{date}"">(?:.*?<td class=""text-end"" data-order=""[^""]*"">){{2}}(.*?)</td>", RegexOptions.Singleline).Groups[1].Value, @"\s+", " ").Trim();

        Assert.Equal(@"45.5 <small class=""text-optimistic"" title=""Dash minus real"">(+2.5)</small>", RealMpg("2026-02-02"));
        Assert.Equal(@"45.5 <small class=""text-optimistic"" title=""Dash minus real"">(+0.3)</small>", RealMpg("2026-02-03"));    // under 0.5: shown too
        Assert.Equal(@"45.5 <small class=""text-body-secondary"" title=""Dash minus real"">(0.0)</small>", RealMpg("2026-02-04")); // exact match
        Assert.Equal(@"45.5 <small class=""text-pessimistic"" title=""Dash minus real"">(-0.3)</small>", RealMpg("2026-02-05"));
        Assert.Equal("", RealMpg("2026-02-06"));
    }

    [DatabaseFact]
    public async Task A_partial_fill_up_has_no_mpg_and_the_next_full_one_covers_it()
    {
        var (client, vehicleId) = await SeedAsync();   // a full fill-up on 1 January
        var fields = FillUp(vehicleId, ("Beta", "Village"));
        (fields["Entry.PartialFill"], fields["Entry.TripMiles"], fields["Entry.TripAverageMpg"]) = ("true", "150", "48");
        Assert.Equal(HttpStatusCode.Redirect, (await client.PostFormAsync("/FuelLog/Create", await client.GetAsync("/FuelLog/Create"), fields)).Status);

        // The next full fill-up's form adds the partial one's 30 litres to its preview.
        var form = await client.GetAsync($"/FuelLog/Create?vehicleId={vehicleId}");
        Assert.Contains(@"id=""calc-mpg"" data-pending-litres=""30.000""", form.Html);

        fields = FillUp(vehicleId, ("Beta", "Village"));
        (fields["Entry.Date"], fields["Entry.TripMiles"], fields["Entry.TripAverageMpg"]) = ("2026-01-09", "600", "46");
        Assert.Equal(HttpStatusCode.Redirect, (await client.PostFormAsync("/FuelLog/Create", await client.GetAsync("/FuelLog/Create"), fields)).Status);

        await using (var db = Db())
            Assert.Equal([false, true, false], await db.FuelEntries.OrderBy(f => f.Date).Select(f => f.PartialFill).ToListAsync());

        foreach (var url in new[] { $"/FuelLog?vehicleId={vehicleId}", $"/Vehicles/Details/{vehicleId}" })
        {
            var log = Regex.Replace((await client.GetAsync(url)).Text, @"\s+", " ");
            string RealMpg(string date) => Regex.Match(log, $@"<td data-order=""{date}"">(?:.*?<td class=""text-end"" data-order=""[^""]*"">){{2}}(.*?)</td>").Groups[1].Value.Trim();

            Assert.Equal(@"<span class=""badge text-bg-secondary"" title=""Not filled to full: the next full fill-up's MPG and p/mile include it"">Partial</span>", RealMpg("2026-01-05"));
            // 600 miles on 30 + 30 litres = 600 / (60 / 4.54609) = 45.5; dash 46.
            Assert.Equal(@"<span title=""Since the last full tank: 60.00 litres and £84.00 with 1 partial fill-up"">45.5</span> <small class=""text-optimistic"" title=""Dash minus real"">(+0.5)</small>", RealMpg("2026-01-09"));
        }
    }

    /// <summary>The value the form's Save anyway button sends, if it has one.</summary>
    private static string? SaveAnyway(PageResponse page) =>
        Regex.Match(page.Html, @"<button type=""submit"" name=""ConfirmedReading"" value=""([^""]*)""") is { Success: true } m
            ? WebUtility.HtmlDecode(m.Groups[1].Value) : null;

    private async Task<(PageClient Client, int VehicleId)> SeedReadingsAsync()
    {
        var (client, vehicleId) = await SeedAsync();   // 1 January, no reading
        await using var db = Db();
        foreach (var (day, odometer) in new[] { (2, 10_000), (20, 10_800) })
            (await TestData.AddFillUpAsync(db, vehicleId, new DateOnly(2026, 1, day), ("Beta", "Village"))).Odometer = odometer;
        await db.SaveChangesAsync();
        return (client, vehicleId);
    }

    [DatabaseFact]
    public async Task An_odd_odometer_reading_is_saved_only_once_confirmed()
    {
        var (client, vehicleId) = await SeedReadingsAsync();
        var fields = FillUp(vehicleId, ("Beta", "Village"));   // 5 January
        (fields["Entry.Odometer"], fields["Entry.TripMiles"]) = ("9999", "300");

        var warned = await client.PostFormAsync("/FuelLog/Create", await client.GetAsync("/FuelLog/Create"), fields);
        Assert.Equal(HttpStatusCode.OK, warned.Status);
        Assert.Contains("The odometer is lower than the previous fill-up's: 10,000 miles on 02/01/2026.", warned.Text);
        Assert.Equal($"{vehicleId}|2026-01-05|9999|300|False", SaveAnyway(warned));
        await using (var db = Db()) Assert.Equal(3, await db.FuelEntries.CountAsync());   // not saved

        // Changed since the warning: checked again, so a different slip isn't let through.
        var changed = await client.PostFormAsync("/FuelLog/Create", warned,
            new() { ["Entry.Odometer"] = "10900", ["ConfirmedReading"] = SaveAnyway(warned)! });
        Assert.Equal(HttpStatusCode.OK, changed.Status);
        Assert.Contains("The odometer is higher than the next fill-up's: 10,800 miles on 20/01/2026.", changed.Text);

        var saved = await client.PostFormAsync("/FuelLog/Create", changed, new() { ["ConfirmedReading"] = SaveAnyway(changed)! });
        Assert.Equal(HttpStatusCode.Redirect, saved.Status);
        await using (var db = Db()) Assert.Contains(10_900, await db.FuelEntries.Select(f => f.Odometer).ToListAsync());
    }

    [DatabaseFact]
    public async Task A_reading_in_step_saves_straight_away_and_the_form_checks_as_you_type()
    {
        var (client, vehicleId) = await SeedReadingsAsync();
        var form = await client.GetAsync($"/FuelLog/Create?vehicleId={vehicleId}");   // today: after both readings
        Assert.Matches(@"id=""odo-warnings"" class=""alert alert-warning py-2 mb-0 d-none"" role=""alert""\s+data-prev-odo=""10800"" data-prev-date=""20/01/2026""\s+data-next-odo="""" data-next-date=""""\s+data-full-odo=""10800"" data-full-date=""20/01/2026""\s+data-tolerance=""10""", form.Html);
        Assert.Null(SaveAnyway(form));

        var fields = FillUp(vehicleId, ("Beta", "Village"));
        (fields["Entry.Odometer"], fields["Entry.TripMiles"]) = ("10300", "296.4");   // 300 miles on from 2 January
        Assert.Equal(HttpStatusCode.Redirect, (await client.PostFormAsync("/FuelLog/Create", form, fields)).Status);
    }

    [DatabaseFact]
    public async Task Trip_miles_are_checked_from_the_last_full_fill_up_and_an_edit_against_its_neighbours()
    {
        var (client, vehicleId) = await SeedReadingsAsync();
        int partialId;
        await using (var db = Db())
        {
            var partial = await TestData.AddFillUpAsync(db, vehicleId, new DateOnly(2026, 1, 25), ("Beta", "Village"));
            (partial.Odometer, partial.PartialFill) = (11_000, true);
            await db.SaveChangesAsync();
            partialId = partial.Id;
        }

        // A full fill-up after the partial one: the trip runs from 10,800 (20 January), not 11,000.
        var fields = FillUp(vehicleId, ("Beta", "Village"));
        (fields["Entry.Date"], fields["Entry.Odometer"], fields["Entry.TripMiles"]) = ("2026-01-30", "11200", "200");
        var warned = await client.PostFormAsync("/FuelLog/Create", await client.GetAsync("/FuelLog/Create"), fields);
        Assert.Contains("Trip miles (200.0) are 200.0 miles fewer than the odometer change since the last full fill-up (400 miles from 10,800 on 20/01/2026).", warned.Text);
        fields["Entry.TripMiles"] = "401";
        Assert.Equal(HttpStatusCode.Redirect, (await client.PostFormAsync("/FuelLog/Create", warned, fields)).Status);

        // Editing the partial one: between 10,800 and 11,200 now.
        var edit = await client.GetAsync($"/FuelLog/Edit/{partialId}");
        Assert.Contains(@"data-prev-odo=""10800""", edit.Html);
        Assert.Contains(@"data-next-odo=""11200""", edit.Html);
        var editWarned = await client.PostFormAsync($"/FuelLog/Edit/{partialId}", edit, new() { ["Entry.Odometer"] = "11300" });
        Assert.Contains("The odometer is higher than the next fill-up's: 11,200 miles on 30/01/2026.", editWarned.Text);
        Assert.Equal(HttpStatusCode.Redirect, (await client.PostFormAsync($"/FuelLog/Edit/{partialId}", edit, new() { ["Entry.Odometer"] = "11100" })).Status);
    }
}
