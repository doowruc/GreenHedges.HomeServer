using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using GreenHedges.HomeServer.VehicleManager.Services;
using GreenHedges.HomeServer.VehicleManager.Tests.Infrastructure;

namespace GreenHedges.HomeServer.VehicleManager.Tests.Pages;

public class DashboardPagesTests(AppFactory app) : DatabaseTest, IClassFixture<AppFactory>
{
    private static readonly DateOnly Today = Reminders.UkToday();

    private static JsonElement Attribute(string html, string name) =>
        JsonDocument.Parse(WebUtility.HtmlDecode(Regex.Match(html, $@"{name}=""([^""]*)""").Groups[1].Value)).RootElement;

    private static List<string> TableRows(string text) => Regex.Matches(text, @"<tr>\s*<td>(.*?)</tr>", RegexOptions.Singleline)
        .Select(m => Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(m.Groups[1].Value, "<[^>]+>", " ")), @"\s+", " ").Trim())
        .ToList();

    [DatabaseFact]
    public async Task The_cost_card_charts_fuel_by_month_year_and_year_on_year()
    {
        await using (var db = Db())
        {
            var id = (await TestData.AddVehicleAsync(db, FakeVehicleApis.NewRegistration())).Id;
            // £60 each (40 litres at £1.50): one today, one a year ago today, one three years ago.
            foreach (var date in new[] { Today, Today.AddYears(-1), Today.AddYears(-3) })
                await TestData.AddFillUpAsync(db, id, date, ("Shell", "Meadowbank"));
        }

        var page = await app.ClientFor(UserId).GetAsync("/");
        Assert.Contains("Cost of ownership", page.Text);
        Assert.Contains("chart.js", page.Html);
        Assert.DoesNotContain("id=\"spend-vehicle\"", page.Html);   // only one vehicle

        // The last 12 months: a year ago today is the month before the first one.
        var monthly = Attribute(page.Html, "data-spend-chart");
        Assert.Equal(Today.ToString("MMM yy"), monthly.GetProperty("labels")[11].GetString());
        var fuel = monthly.GetProperty("vehicles")[0].GetProperty("fuel").EnumerateArray().Select(a => a.GetDecimal()).ToList();
        Assert.Equal([0m, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 60m], fuel);

        var trend = Attribute(page.Html, "data-spend-trend");
        Assert.Equal([Today.Year, Today.Year - 1, Today.Year - 2, Today.Year - 3], trend.EnumerateArray().Select(y => y.GetProperty("year").GetInt32()));

        // This year is level with last year to the same day; the empty year has no change after it.
        Assert.Equal([
            $"{Today.Year} to {Today:d MMM} £60 £0 £0 £60 0% 1",
            $"{Today.Year - 1} £60 £0 £0 £60 – 1",
            $"{Today.Year - 2} £0 £0 £0 £0 −100% 0",
            $"{Today.Year - 3} £60 £0 £0 £60 – 1"
        ], TableRows(page.Text));
    }

    [DatabaseFact]
    public async Task The_cost_card_adds_maintenance_and_annual_costs_and_offers_a_choice_of_vehicle()
    {
        var day = new DateOnly(Today.Year, 1, 1);   // so all of it is this year, and the annual part to today
        await using (var db = Db())
        {
            var car = await TestData.AddVehicleAsync(db, FakeVehicleApis.NewRegistration());
            var van = await TestData.AddVehicleAsync(db, FakeVehicleApis.NewRegistration());
            van.Model = "Van";
            db.Expenses.Add(new Models.Expense
            {
                VehicleId = car.Id, Date = day, Supplier = "Test Motors",
                Lines =
                [
                    new() { Sequence = 1, Category = Models.ExpenseCategory.Repair, Description = "Pads", Net = 100, Vat = 20 },
                    new() { Sequence = 2, Category = Models.ExpenseCategory.Tax, Description = "Tax", Net = 30, CoversMonths = 1 }
                ]
            });
            await db.SaveChangesAsync();
            await TestData.AddFillUpAsync(db, van.Id, day, ("Shell", "Meadowbank"));   // £60
        }

        var page = await app.ClientFor(UserId).GetAsync("/");
        Assert.Contains("<option value=\"\">All vehicles</option>", page.Html);
        Assert.Matches(@"<option value=""\d+"">Test Car</option>", page.Html);
        var annual = Today.Month > 1 || Today.Day == 31 ? "£30" : $"£{30m * Today.Day / 31:0}";
        Assert.Equal($"{Today.Year} to {Today:d MMM} £60 £120 {annual}", string.Join(" ", TableRows(page.Text).Single().Split(' ').Take(7)));
    }

    [DatabaseFact]
    public async Task No_costs_means_no_cost_card()
    {
        await using (var db = Db()) await TestData.AddVehicleAsync(db, FakeVehicleApis.NewRegistration());

        var page = await app.ClientFor(UserId).GetAsync("/");
        Assert.DoesNotContain("Cost of ownership", page.Text);
        Assert.DoesNotContain("chart.js", page.Html);
    }
}
