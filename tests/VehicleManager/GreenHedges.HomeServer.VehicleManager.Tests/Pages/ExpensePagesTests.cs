using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using GreenHedges.HomeServer.VehicleManager.Models;
using GreenHedges.HomeServer.VehicleManager.Services;
using GreenHedges.HomeServer.VehicleManager.Tests.Infrastructure;

namespace GreenHedges.HomeServer.VehicleManager.Tests.Pages;

public class ExpensePagesTests(AppFactory app) : DatabaseTest, IClassFixture<AppFactory>
{
    private async Task<int> AddVehicleAsync()
    {
        await using var db = Db();
        return (await TestData.AddVehicleAsync(db, FakeVehicleApis.NewRegistration())).Id;
    }

    /// <summary>
    /// A made-up garage invoice: an MOT (no VAT), labour for brakes and two parts, as the form's lines, in order.
    /// Net £240.00, VAT £37.00, total £277.00.
    /// </summary>
    private static Dictionary<string, string> Invoice(string date = "2026-11-20") => new()
    {
        ["Expense.Date"] = date, ["Expense.Supplier"] = " Test   Motors ", ["Expense.InvoiceNumber"] = "INV-1", ["Expense.Mileage"] = "",
        ["Expense.Lines[0].Kind"] = "Labour", ["Expense.Lines[0].Category"] = "Mot", ["Expense.Lines[0].Description"] = "MOT test",
        ["Expense.Lines[0].Quantity"] = "1", ["Expense.Lines[0].Net"] = "55.00", ["Expense.Lines[0].Vat"] = "",
        ["Expense.Lines[1].Kind"] = "Labour", ["Expense.Lines[1].Category"] = "Repair", ["Expense.Lines[1].Description"] = "Fit rear pads",
        ["Expense.Lines[1].Quantity"] = "1", ["Expense.Lines[1].Net"] = "80.00", ["Expense.Lines[1].Vat"] = "16.00",
        ["Expense.Lines[2].Kind"] = "Part", ["Expense.Lines[2].Category"] = "Repair", ["Expense.Lines[2].Description"] = "Rear pads",
        ["Expense.Lines[2].PartNumber"] = "RP-100", ["Expense.Lines[2].Quantity"] = "2", ["Expense.Lines[2].Net"] = "105.00", ["Expense.Lines[2].Vat"] = "21.00"
    };

    private async Task<PageResponse> AddExpenseAsync(PageClient client, int vehicleId, Dictionary<string, string> fields)
    {
        var form = await client.GetAsync($"/Vehicles/{vehicleId}/Expenses/Create");
        Assert.True(form.Status == HttpStatusCode.OK, $"{form.Status}: {form.Text[..Math.Min(form.Text.Length, 3000)]}");
        return await client.PostFormAsync($"/Vehicles/{vehicleId}/Expenses/Create", form, fields);
    }

    private static string Flat(string text) => Regex.Replace(Regex.Replace(text, "<[^>]+>", ""), @"\s+", " ");

    [DatabaseFact]
    public async Task Adding_an_invoice_keeps_its_lines_in_order_and_lists_it_on_the_vehicle()
    {
        var id = await AddVehicleAsync();
        var client = app.ClientFor(UserId);

        var added = await AddExpenseAsync(client, id, Invoice());
        Assert.True(added.Status == HttpStatusCode.Redirect, added.Errors);
        Assert.Equal($"/Vehicles/Details/{id}?tab=expenses", added.Location);

        await using (var db = Db())
        {
            var expense = await db.Expenses.Include(x => x.Lines).SingleAsync();
            Assert.All(expense.Lines.Cast<Common.Web.Data.AuditedEntity>().Prepend(expense), row => Assert.Equal((UserId, UserId), (row.AddedBy, row.ModifiedBy)));
            Assert.Equal(("Test Motors", (string?)"INV-1", (int?)null), (expense.Supplier, expense.InvoiceNumber, expense.Mileage));
            Assert.Equal(
                [(1, ExpenseLineKind.Labour, ExpenseCategory.Mot, "MOT test", (string?)null, 1m, 55m, 0m),
                 (2, ExpenseLineKind.Labour, ExpenseCategory.Repair, "Fit rear pads", null, 1m, 80m, 16m),
                 (3, ExpenseLineKind.Part, ExpenseCategory.Repair, "Rear pads", "RP-100", 2m, 105m, 21m)],
                expense.Lines.OrderBy(l => l.Sequence).Select(l => (l.Sequence, l.Kind, l.Category, l.Description, l.PartNumber, l.Quantity, l.Net, l.Vat)));
        }

        var page = await client.GetAsync($"/Vehicles/Details/{id}?tab=expenses");
        Assert.Contains("Added the expense on 20/11/2026: £277.00.", page.Text);
        Assert.Contains("class=\"nav-link active\"", Regex.Match(page.Html, "<a [^>]*data-tab=\"expenses\"[^>]*>").Value);
        var text = Flat(page.Text);
        Assert.Contains("Test Motors MOT test + 2 more MOT Repair", text);
        Assert.Contains("£240.00 £37.00 £277.00", text);
        Assert.Contains($"href=\"/Vehicles/{id}/Expenses/Edit/", page.Html);
        // Its lines, in a dialog.
        Assert.Contains("Rear pads RP-100 2 £105.00 £21.00 £126.00", text);
        Assert.Contains("Total £240.00 £37.00 £277.00", text);
    }

    [DatabaseFact]
    public async Task The_form_starts_from_today_with_one_line_and_suggests_suppliers_and_garages_used_before()
    {
        var id = await AddVehicleAsync();
        await using (var db = Db())
        {
            db.ServiceRecords.Add(new ServiceRecord { VehicleId = id, Date = new DateOnly(2026, 1, 1), Mileage = 1000, Garage = "Main Dealer" });
            await db.SaveChangesAsync();
        }
        var client = app.ClientFor(UserId);
        await AddExpenseAsync(client, id, Invoice());

        var form = await client.GetAsync($"/Vehicles/{id}/Expenses/Create");
        Assert.Contains($"value=\"{Reminders.UkToday():yyyy-MM-dd}\"", form.Html);
        Assert.Contains("name=\"Expense.Lines[0].Description\"", form.Html);
        Assert.DoesNotContain("name=\"Expense.Lines[1].Description\"", form.Html);
        Assert.Contains("data-suppliers=\"[&quot;Main Dealer&quot;,&quot;Test Motors&quot;]\"", form.Html);
        Assert.Contains("<option value=\"Disposables\">Disposables</option>", form.Html);
        Assert.DoesNotContain("ParkingAndTolls", form.Html);
    }

    [DatabaseFact]
    public async Task An_expense_needs_a_description_and_net_amount_on_each_line()
    {
        var id = await AddVehicleAsync();
        var client = app.ClientFor(UserId);
        var fields = Invoice();
        fields["Expense.Lines[1].Description"] = "";
        fields["Expense.Lines[2].Net"] = "";

        var page = await AddExpenseAsync(client, id, fields);
        Assert.Equal(HttpStatusCode.OK, page.Status);
        Assert.Contains("The Description field is required.", page.Text);
        Assert.Contains("The Net (£) field is required.", page.Text);
        Assert.Contains("name=\"Expense.Lines[2].Description\"", page.Html);   // every line is still there
        await using var check = Db();
        Assert.False(await check.Expenses.AnyAsync());
    }

    [DatabaseFact]
    public async Task An_expense_cant_be_after_the_vehicle_went()
    {
        var id = await AddVehicleAsync();
        await using (var db = Db())
        {
            var vehicle = await db.Vehicles.SingleAsync();
            (vehicle.DisposalMethod, vehicle.DisposedDate) = (DisposalMethod.Sold, new DateOnly(2026, 6, 1));
            await db.SaveChangesAsync();
        }
        var client = app.ClientFor(UserId);

        var after = await AddExpenseAsync(client, id, Invoice("2026-06-02"));
        Assert.Equal(HttpStatusCode.OK, after.Status);
        Assert.Contains("The vehicle was sold on 01/06/2026.", after.Text);

        var before = await AddExpenseAsync(client, id, Invoice("2026-05-20"));
        Assert.True(before.Status == HttpStatusCode.Redirect, before.Errors);
    }

    [DatabaseFact]
    public async Task Editing_updates_lines_in_place_adds_and_removes_them()
    {
        var id = await AddVehicleAsync();
        var client = app.ClientFor(UserId);
        await AddExpenseAsync(client, id, Invoice());
        int expenseId, firstLineId;
        await using (var db = Db())
        {
            var expense = await db.Expenses.Include(x => x.Lines).SingleAsync();
            (expenseId, firstLineId) = (expense.Id, expense.Lines.Single(l => l.Sequence == 1).Id);
        }
        var url = $"/Vehicles/{id}/Expenses/Edit/{expenseId}";

        var edit = await client.GetAsync(url);
        Assert.Contains("value=\"RP-100\"", edit.Html);
        Assert.Contains("name=\"Expense.Lines[2].Description\"", edit.Html);

        // Two lines become one with a changed amount (as the form sends after a line is removed: the rest renumbered).
        var fields = new Dictionary<string, string>
        {
            ["Expense.Lines[0].Net"] = "50.00",
            ["Expense.Lines[1].Description"] = "Wiper blades", ["Expense.Lines[1].Kind"] = "Part", ["Expense.Lines[1].Category"] = "Other",
            ["Expense.Lines[1].Net"] = "20.00", ["Expense.Lines[1].Vat"] = "4.00", ["Expense.Lines[1].PartNumber"] = ""
        };
        var third = Regex.Matches(edit.Html, @"<tr class=""expense-line"">.*?</tr>", RegexOptions.Singleline)[2];
        var form = edit with { Html = edit.Html.Remove(third.Index, third.Length) };
        var saved = await client.PostFormAsync(url, form, fields);
        Assert.True(saved.Status == HttpStatusCode.Redirect, saved.Errors);

        await using (var db = Db())
        {
            var lines = await db.ExpenseLines.OrderBy(l => l.Sequence).ToListAsync();
            Assert.Equal([(1, "MOT test", 50m, 0m), (2, "Wiper blades", 20m, 4m)], lines.Select(l => (l.Sequence, l.Description, l.Net, l.Vat)));
            Assert.Equal(firstLineId, lines[0].Id);   // updated in place
        }

        // And a line added.
        edit = await client.GetAsync(url);
        saved = await client.PostFormAsync(url, edit, new()
        {
            ["Expense.Lines[2].Kind"] = "Fee", ["Expense.Lines[2].Category"] = "Other", ["Expense.Lines[2].Description"] = "Disposal fee",
            ["Expense.Lines[2].Quantity"] = "1", ["Expense.Lines[2].Net"] = "2.50"
        });
        Assert.True(saved.Status == HttpStatusCode.Redirect, saved.Errors);
        await using var check = Db();
        Assert.Equal(["MOT test", "Wiper blades", "Disposal fee"], await check.ExpenseLines.OrderBy(l => l.Sequence).Select(l => l.Description).ToListAsync());
    }

    [DatabaseFact]
    public async Task A_conflicting_edit_isnt_saved_even_when_only_the_lines_changed()
    {
        var id = await AddVehicleAsync();
        var client = app.ClientFor(UserId);
        await AddExpenseAsync(client, id, Invoice());
        int expenseId;
        await using (var db = Db()) expenseId = (await db.Expenses.SingleAsync()).Id;
        var url = $"/Vehicles/{id}/Expenses/Edit/{expenseId}";

        var stale = await client.GetAsync(url);
        var first = await client.PostFormAsync(url, await client.GetAsync(url), new() { ["Expense.Lines[0].Net"] = "56.00" });
        Assert.True(first.Status == HttpStatusCode.Redirect, first.Errors);
        var conflict = await client.PostFormAsync(url, stale, new() { ["Expense.Lines[0].Net"] = "57.00" });
        Assert.Equal(HttpStatusCode.OK, conflict.Status);
        Assert.Contains("Someone changed this expense after you opened it", conflict.Text);
        await using var check = Db();
        Assert.Equal(56m, (await check.ExpenseLines.SingleAsync(l => l.Sequence == 1)).Net);
    }

    [DatabaseFact]
    public async Task Deleting_an_expense_takes_its_lines_with_it()
    {
        var id = await AddVehicleAsync();
        var client = app.ClientFor(UserId);
        await AddExpenseAsync(client, id, Invoice());
        int expenseId;
        await using (var db = Db()) expenseId = (await db.Expenses.SingleAsync()).Id;

        var url = $"/Vehicles/{id}/Expenses/Delete/{expenseId}";
        var confirm = await client.GetAsync(url);
        Assert.Contains("Delete the expense for Test Car on 20/11/2026 from Test Motors (invoice INV-1), £277.00 (MOT, Repair)?", Flat(confirm.Text));
        var deleted = await client.PostFormAsync(url, confirm);
        Assert.Equal((HttpStatusCode.Redirect, $"/Vehicles/Details/{id}?tab=expenses"), (deleted.Status, deleted.Location));

        await using var check = Db();
        Assert.False(await check.Expenses.AnyAsync());
        Assert.False(await check.ExpenseLines.AnyAsync());
    }

    [DatabaseFact]
    public async Task Deleting_the_vehicle_takes_its_expenses_with_it()
    {
        var id = await AddVehicleAsync();
        var client = app.ClientFor(UserId);
        await AddExpenseAsync(client, id, Invoice());

        var confirm = await client.GetAsync($"/Vehicles/Delete/{id}");
        Assert.Contains("This will also delete its 1 expense(s).", confirm.Text);
        var deleted = await client.PostFormAsync($"/Vehicles/Delete/{id}", confirm);
        Assert.Equal(HttpStatusCode.Redirect, deleted.Status);

        await using var check = Db();
        Assert.False(await check.Expenses.AnyAsync());
        Assert.False(await check.ExpenseLines.AnyAsync());
    }

    [DatabaseFact]
    public async Task An_expense_is_only_found_under_its_own_vehicle_and_user()
    {
        var id = await AddVehicleAsync();
        var otherVehicle = await AddVehicleAsync();
        var client = app.ClientFor(UserId);
        await AddExpenseAsync(client, id, Invoice());
        int expenseId;
        await using (var db = Db()) expenseId = (await db.Expenses.SingleAsync()).Id;

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/Vehicles/{otherVehicle}/Expenses/Edit/{expenseId}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/Vehicles/{otherVehicle}/Expenses/Delete/{expenseId}")).Status);

        var other = app.ClientFor(NewUser());
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/Vehicles/{id}/Expenses/Create")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/Vehicles/{id}/Expenses/Edit/{expenseId}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/Vehicles/{id}/Expenses/Delete/{expenseId}")).Status);
    }

    [DatabaseFact]
    public async Task Estimate_gives_the_mileage_on_the_date_from_the_vehicles_readings()
    {
        var id = await AddVehicleAsync();
        await using (var db = Db())
        {
            (await TestData.AddFillUpAsync(db, id, new DateOnly(2026, 1, 1), ("Shell", "Meadowbank"))).Odometer = 10000;
            (await TestData.AddFillUpAsync(db, id, new DateOnly(2026, 1, 31), ("Shell", "Meadowbank"))).Odometer = 13000;
            await db.SaveChangesAsync();
        }
        var response = await app.ClientFor(UserId).GetResponseAsync($"/Vehicles/{id}/Expenses/Create?handler=Estimate&date=2026-01-16");
        var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(11500, json.GetProperty("mileage").GetInt32());
    }

    [DatabaseFact]
    public async Task Estimate_counts_other_expenses_but_not_the_one_being_edited()
    {
        var id = await AddVehicleAsync();
        int first, second;
        await using (var db = Db())
        {
            (await TestData.AddFillUpAsync(db, id, new DateOnly(2026, 1, 1), ("Shell", "Meadowbank"))).Odometer = 10000;
            var a = new Expense { VehicleId = id, Date = new DateOnly(2026, 1, 31), Supplier = "Test Motors", Mileage = 13000 };
            var b = new Expense { VehicleId = id, Date = new DateOnly(2026, 3, 2), Supplier = "Test Motors", Mileage = 18000 };
            db.Expenses.AddRange(a, b);
            await db.SaveChangesAsync();
            (first, second) = (a.Id, b.Id);
        }
        var client = app.ClientFor(UserId);
        async Task<JsonElement> EstimateAsync(string page) => JsonDocument.Parse(
            await (await client.GetResponseAsync($"/Vehicles/{id}/Expenses/{page}?handler=Estimate&date=2026-01-16")).Content.ReadAsStringAsync()).RootElement;

        // Between the fill-up and the first expense.
        var created = await EstimateAsync("Create");
        Assert.Equal(11500, created.GetProperty("mileage").GetInt32());
        Assert.Contains("13,000 miles at an expense on 31/01/2026", created.GetProperty("basis").GetString());
        // Editing the first leaves it out: between the fill-up and the second (8,000 miles in 60 days).
        Assert.Equal(12000, (await EstimateAsync($"Edit/{first}")).GetProperty("mileage").GetInt32());
        Assert.Equal(11500, (await EstimateAsync($"Edit/{second}")).GetProperty("mileage").GetInt32());
    }

    /// <summary>Two MOT tests for the vehicle: a pass on 20/11/2026 at 52,000 miles and a fail a year before. Returns their ids.</summary>
    private async Task<(int Pass, int Fail)> AddMotTestsAsync(int vehicleId)
    {
        await using var db = Db();
        var vehicle = await db.Vehicles.SingleAsync(v => v.Id == vehicleId);
        var pass = new MotTest { CompletedDate = new DateTime(2026, 11, 20, 10, 0, 0), Passed = true, Odometer = 52000 };
        var fail = new MotTest { CompletedDate = new DateTime(2025, 11, 18, 10, 0, 0), Passed = false, Odometer = 45000 };
        vehicle.MotTests.Add(pass);
        vehicle.MotTests.Add(fail);
        await db.SaveChangesAsync();
        return (pass.Id, fail.Id);
    }

    [DatabaseFact]
    public async Task An_expense_links_to_one_of_the_vehicles_MOT_tests_and_takes_its_mileage()
    {
        var id = await AddVehicleAsync();
        var (pass, fail) = await AddMotTestsAsync(id);
        var client = app.ClientFor(UserId);

        var form = await client.GetAsync($"/Vehicles/{id}/Expenses/Create");
        var select = Regex.Match(form.Html, "<select[^>]*name=\"Expense.MotTestId\".*?</select>", RegexOptions.Singleline).Value;
        Assert.Equal(["None", "20/11/2026, pass, 52,000 miles", "18/11/2025, fail, 45,000 miles"],
            Regex.Matches(select, "<option[^>]*>([^<]*)</option>").Select(m => m.Groups[1].Value));
        Assert.Contains($"value=\"{pass}\" data-date=\"2026-11-20\" data-miles=\"52000\"", select);

        var fields = Invoice();
        fields["Expense.MotTestId"] = pass.ToString();
        var added = await client.PostFormAsync($"/Vehicles/{id}/Expenses/Create", form, fields);
        Assert.True(added.Status == HttpStatusCode.Redirect, added.Errors);
        await using (var db = Db())
        {
            var expense = await db.Expenses.SingleAsync();
            Assert.Equal(((int?)pass, (int?)52000, false), (expense.MotTestId, expense.Mileage, expense.MileageEstimated));
        }

        // The MOT tab lists it against the test, and its dialog says which test it was for.
        var page = await client.GetAsync($"/Vehicles/Details/{id}?tab=mot");
        var text = Flat(page.Text);
        Assert.Contains("Test Motors: MOT £55.00 · other work £222.00", text);
        Assert.Contains("For the MOT on 20/11/2026 (pass).", text);
        Assert.Matches("data-bs-target=\"#expense-\\d+\"", page.Html);
        Assert.Single(Regex.Matches(page.Html, "<div class=\"modal[^\"]*\" id=\"expense-\\d+\""));
    }

    [DatabaseFact]
    public async Task An_expense_cant_link_to_another_vehicles_MOT_test()
    {
        var id = await AddVehicleAsync();
        await AddMotTestsAsync(id);
        var other = await AddVehicleAsync();
        var (otherPass, _) = await AddMotTestsAsync(other);
        var client = app.ClientFor(UserId);

        var form = await client.GetAsync($"/Vehicles/{id}/Expenses/Create");
        var fields = Invoice();
        fields["Expense.MotTestId"] = otherPass.ToString();
        var page = await client.PostFormAsync($"/Vehicles/{id}/Expenses/Create", form with
        {
            Html = form.Html.Replace("<option value=\"\">None</option>", $"<option value=\"\">None</option><option value=\"{otherPass}\">Other</option>")
        }, fields);
        Assert.Equal(HttpStatusCode.OK, page.Status);
        Assert.Contains("Choose one of this vehicle&#x27;s MOT tests.", page.Html);
        await using var check = Db();
        Assert.False(await check.Expenses.AnyAsync());
    }

    [DatabaseFact]
    public async Task Deleting_a_vehicle_with_an_expense_linked_to_its_MOT_test_takes_both()
    {
        var id = await AddVehicleAsync();
        var (pass, _) = await AddMotTestsAsync(id);
        var client = app.ClientFor(UserId);
        var fields = Invoice();
        fields["Expense.MotTestId"] = pass.ToString();
        Assert.Equal(HttpStatusCode.Redirect, (await AddExpenseAsync(client, id, fields)).Status);

        var confirm = await client.GetAsync($"/Vehicles/Delete/{id}");
        var deleted = await client.PostFormAsync($"/Vehicles/Delete/{id}", confirm);
        Assert.Equal(HttpStatusCode.Redirect, deleted.Status);
        await using var check = Db();
        Assert.False(await check.Expenses.AnyAsync());
        Assert.False(await check.MotTests.AnyAsync());
    }

    /// <summary>Two services for the vehicle: 18/11/2026 at Main Dealer (an estimated 51,800 miles) and a year before. Returns their ids.</summary>
    private async Task<(int Latest, int Earlier)> AddServicesAsync(int vehicleId)
    {
        await using var db = Db();
        var latest = new ServiceRecord { VehicleId = vehicleId, Date = new DateOnly(2026, 11, 18), Mileage = 51800, MileageEstimated = true, Garage = "Main Dealer" };
        var earlier = new ServiceRecord { VehicleId = vehicleId, Date = new DateOnly(2025, 11, 10), Mileage = 44000, Garage = "Local Garage" };
        db.ServiceRecords.AddRange(latest, earlier);
        await db.SaveChangesAsync();
        return (latest.Id, earlier.Id);
    }

    [DatabaseFact]
    public async Task An_expense_links_to_one_of_the_vehicles_services_and_takes_its_mileage()
    {
        var id = await AddVehicleAsync();
        var (latest, _) = await AddServicesAsync(id);
        var client = app.ClientFor(UserId);

        var form = await client.GetAsync($"/Vehicles/{id}/Expenses/Create");
        var select = Regex.Match(form.Html, "<select[^>]*name=\"Expense.ServiceRecordId\".*?</select>", RegexOptions.Singleline).Value;
        Assert.Equal(["None", "18/11/2026, Main Dealer, 51,800 miles", "10/11/2025, Local Garage, 44,000 miles"],
            Regex.Matches(select, "<option[^>]*>([^<]*)</option>").Select(m => m.Groups[1].Value));
        Assert.Contains($"value=\"{latest}\" data-date=\"2026-11-18\" data-miles=\"51800\" data-estimated=\"true\"", select);

        var fields = Invoice();
        fields["Expense.ServiceRecordId"] = latest.ToString();
        var added = await client.PostFormAsync($"/Vehicles/{id}/Expenses/Create", form, fields);
        Assert.True(added.Status == HttpStatusCode.Redirect, added.Errors);
        await using (var db = Db())
        {
            var expense = await db.Expenses.SingleAsync();
            Assert.Equal(((int?)latest, (int?)51800, true), (expense.ServiceRecordId, expense.Mileage, expense.MileageEstimated));
        }

        // The service history shows what it cost, opening the expense, whose dialog says which service it was for.
        var page = await client.GetAsync($"/Vehicles/Details/{id}?tab=services");
        Assert.Matches(@"data-bs-target=""#expense-\d+""\s+title=""Test Motors, 20/11/2026: see the lines"">&#xA3;277.00</a>", page.Html);
        Assert.Contains("For the service on 18/11/2026 at Main Dealer.", Flat(page.Text));
    }

    [DatabaseFact]
    public async Task An_expense_cant_link_to_another_vehicles_service()
    {
        var id = await AddVehicleAsync();
        await AddServicesAsync(id);
        var other = await AddVehicleAsync();
        var (otherService, _) = await AddServicesAsync(other);
        var client = app.ClientFor(UserId);

        var form = await client.GetAsync($"/Vehicles/{id}/Expenses/Create");
        var fields = Invoice();
        fields["Expense.ServiceRecordId"] = otherService.ToString();
        var page = await client.PostFormAsync($"/Vehicles/{id}/Expenses/Create", form with
        {
            Html = Regex.Replace(form.Html, "(<select[^>]*name=\"Expense.ServiceRecordId\"[^>]*>)", $"$1<option value=\"{otherService}\">Other</option>")
        }, fields);
        Assert.Equal(HttpStatusCode.OK, page.Status);
        Assert.Contains("Choose one of this vehicle&#x27;s services.", page.Html);
        await using var check = Db();
        Assert.False(await check.Expenses.AnyAsync());
    }

    [DatabaseFact]
    public async Task Deleting_a_service_keeps_its_expense_without_the_link()
    {
        var id = await AddVehicleAsync();
        var (latest, _) = await AddServicesAsync(id);
        var client = app.ClientFor(UserId);
        var fields = Invoice();
        fields["Expense.ServiceRecordId"] = latest.ToString();
        Assert.Equal(HttpStatusCode.Redirect, (await AddExpenseAsync(client, id, fields)).Status);

        var url = $"/Vehicles/{id}/Services/Delete/{latest}";
        var confirm = await client.GetAsync(url);
        Assert.Contains("Its expense stays, without the link to it.", Flat(confirm.Text));
        var deleted = await client.PostFormAsync(url, confirm);
        Assert.Equal(HttpStatusCode.Redirect, deleted.Status);

        await using var check = Db();
        Assert.False(await check.ServiceRecords.AnyAsync(s => s.Id == latest));
        Assert.Null((await check.Expenses.SingleAsync()).ServiceRecordId);
    }

    [DatabaseFact]
    public async Task Deleting_a_vehicle_with_an_expense_linked_to_its_service_takes_both()
    {
        var id = await AddVehicleAsync();
        var (latest, _) = await AddServicesAsync(id);
        var client = app.ClientFor(UserId);
        var fields = Invoice();
        fields["Expense.ServiceRecordId"] = latest.ToString();
        Assert.Equal(HttpStatusCode.Redirect, (await AddExpenseAsync(client, id, fields)).Status);

        var deleted = await client.PostFormAsync($"/Vehicles/Delete/{id}", await client.GetAsync($"/Vehicles/Delete/{id}"));
        Assert.Equal(HttpStatusCode.Redirect, deleted.Status);
        await using var check = Db();
        Assert.False(await check.Expenses.AnyAsync());
        Assert.False(await check.ServiceRecords.AnyAsync());
    }

    [DatabaseFact]
    public async Task A_tax_line_keeps_how_long_it_covers_and_other_lines_dont()
    {
        var id = await AddVehicleAsync();
        var client = app.ClientFor(UserId);
        var fields = Invoice();
        fields["Expense.Lines[0].Category"] = "Tax";
        fields["Expense.Lines[0].CoversMonths"] = "1";
        fields["Expense.Lines[1].CoversMonths"] = "6";   // hidden on a repair line, so ignored
        var added = await AddExpenseAsync(client, id, fields);
        Assert.True(added.Status == HttpStatusCode.Redirect, added.Errors);

        await using (var db = Db())
            Assert.Equal([(int?)1, null, null], await db.ExpenseLines.OrderBy(l => l.Sequence).Select(l => l.CoversMonths).ToListAsync());

        int expenseId;
        await using (var db = Db()) expenseId = (await db.Expenses.SingleAsync()).Id;
        var edit = await client.GetAsync($"/Vehicles/{id}/Expenses/Edit/{expenseId}");
        Assert.Matches(@"<option value=""1"" selected=""selected"">1 month</option>", edit.Html);
        Assert.Contains("Covers 1 month", Flat((await client.GetAsync($"/Vehicles/Details/{id}?tab=expenses")).Text));

        var bad = await client.PostFormAsync($"/Vehicles/{id}/Expenses/Edit/{expenseId}", edit, new() { ["Expense.Lines[0].CoversMonths"] = "3" });
        Assert.Equal(HttpStatusCode.OK, bad.Status);
        Assert.Contains("Choose 12, 6 or 1 months.", bad.Text);
    }

    [DatabaseFact]
    public async Task The_dashboard_and_an_empty_tab_offer_to_add_one()
    {
        var id = await AddVehicleAsync();
        var client = app.ClientFor(UserId);
        Assert.Contains($"href=\"/Vehicles/{id}/Expenses/Create\"", (await client.GetAsync("/")).Html);
        var page = await client.GetAsync($"/Vehicles/Details/{id}?tab=expenses");
        Assert.Contains("No expenses recorded yet", page.Text);
        Assert.Contains($"href=\"/Vehicles/{id}/Expenses/Create\"", page.Html);
    }
}
