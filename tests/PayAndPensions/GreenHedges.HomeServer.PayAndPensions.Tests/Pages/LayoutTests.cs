using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Text.RegularExpressions;
using GreenHedges.HomeServer.PayAndPensions.Tests.Infrastructure;

namespace GreenHedges.HomeServer.PayAndPensions.Tests.Pages;

/// <summary>What every page shares: the navbar's people switcher and Bootstrap tooltips.</summary>
public class LayoutTests(AppFactory app) : DatabaseTest, IClassFixture<AppFactory>
{
    /// <summary>The switcher's people, as "name → link", the current one marked "*".</summary>
    private static List<string> Switcher(PageResponse page) =>
        Regex.Matches(Regex.Match(page.Html, "<ul class=\"navbar-nav nav-pills person-switcher\".*?</ul>", RegexOptions.Singleline).Value,
                "<a href=\"([^\"]*)\" class=\"nav-link[^\"]*?( active)?\"[^>]*>([^<]*)</a>")
            .Select(m => $"{m.Groups[3].Value} → {WebUtility.HtmlDecode(m.Groups[1].Value)}{(m.Groups[2].Success ? " *" : "")}")
            .ToList();

    private async Task<(int Alex, int Sam, int AlexPayslip)> TwoPeopleAsync()
    {
        await using var db = Db();
        var alex = await TestData.AddPersonAsync(db, "Alex");
        var sam = await TestData.AddPersonAsync(db, "Sam");
        var payslip = await TestData.AddPayslipAsync(db, alex, 2025, 3, ("Salary", 3000m));
        return (alex.Id, sam.Id, payslip.Id);
    }

    [DatabaseFact]
    public async Task A_persons_page_switches_to_the_same_page_for_the_other_person()
    {
        var (alex, sam, _) = await TwoPeopleAsync();
        var client = app.ClientFor(UserId);

        Assert.Equal([$"Alex → /People/{alex}/Payslips?year=2025 *", $"Sam → /People/{sam}/Payslips?year=2025"],
            Switcher(await client.GetAsync($"/People/{alex}/Payslips?year=2025")));
        Assert.Equal([$"Alex → /People/{alex}/TaxYears", $"Sam → /People/{sam}/TaxYears *"],
            Switcher(await client.GetAsync($"/People/{sam}/TaxYears")));
        Assert.Equal([$"Alex → /People/{alex}/Payslips/Create *", $"Sam → /People/{sam}/Payslips/Create"],
            Switcher(await client.GetAsync($"/People/{alex}/Payslips/Create")));
    }

    [DatabaseFact]
    public async Task An_items_page_switches_to_the_other_persons_list()
    {
        var (alex, sam, payslip) = await TwoPeopleAsync();

        var switcher = Switcher(await app.ClientFor(UserId).GetAsync($"/People/{alex}/Payslips/Edit/{payslip}"));

        Assert.Equal($"Sam → /People/{sam}/Payslips", switcher[1]);
    }

    [DatabaseFact]
    public async Task Other_pages_switch_to_the_persons_dashboard()
    {
        var (alex, sam, _) = await TwoPeopleAsync();
        var client = app.ClientFor(UserId);

        Assert.Equal([$"Alex → /?person={alex}", $"Sam → /?person={sam}"], Switcher(await client.GetAsync("/People")));
        // The dashboard shows the first person with payslips, and the switcher says so.
        Assert.Equal([$"Alex → /?person={alex} *", $"Sam → /?person={sam}"], Switcher(await client.GetAsync("/")));
    }

    [DatabaseFact]
    public async Task With_one_person_there_is_nothing_to_switch_to()
    {
        await using (var db = Db()) await TestData.AddPersonAsync(db, "Alex");
        Assert.DoesNotContain("person-switcher", (await app.ClientFor(UserId).GetAsync("/People")).Html);
    }

    [DatabaseFact]
    public async Task Titles_become_Bootstrap_tooltips_from_Common_Web()
    {
        var client = app.ClientFor(UserId);
        var page = (await client.GetAsync("/People")).Html;
        // After Bootstrap's script, which it needs; the styles for its marks too.
        var script = Regex.Match(page, @"<script src=""(/_content/GreenHedges\.HomeServer\.Common\.Web/tooltips[^""]*\.js)""").Groups[1].Value;
        var styles = Regex.Match(page, @"<link rel=""stylesheet"" href=""(/_content/GreenHedges\.HomeServer\.Common\.Web/tooltips[^""]*\.css)""").Groups[1].Value;
        Assert.True(page.IndexOf("bootstrap.bundle.min.js", StringComparison.Ordinal) < page.IndexOf(script, StringComparison.Ordinal));

        Assert.Contains("new bootstrap.Tooltip(", await (await client.GetResponseAsync(script)).Content.ReadAsStringAsync());
        Assert.Contains(".has-tip {", await (await client.GetResponseAsync(styles)).Content.ReadAsStringAsync());
    }

    [DatabaseFact]
    public async Task Signed_out_pages_have_no_switcher()
    {
        await TwoPeopleAsync();
        var page = await app.ClientFor(null).GetAsync("/Account/SignedOut");
        Assert.Equal(HttpStatusCode.OK, page.Status);
        Assert.DoesNotContain("person-switcher", page.Html);
    }

    [DatabaseFact]
    public async Task The_pensions_menu_has_the_providers_and_each_persons_pensions()
    {
        var (alex, sam, _) = await TwoPeopleAsync();

        var page = await app.ClientFor(UserId).GetAsync("/People");

        var menu = Regex.Match(page.Html, ">Pensions</button>.*?</ul>", RegexOptions.Singleline).Value;
        Assert.Equal(["/PensionProviders", $"/People/{alex}/Pensions", $"/People/{sam}/Pensions"],
            Regex.Matches(menu, "href=\"([^\"]*)\"").Select(m => m.Groups[1].Value));
        Assert.Contains("Sam's pensions", WebUtility.HtmlDecode(menu));
    }

    [DatabaseFact]
    public async Task A_pensions_own_page_switches_to_the_other_persons_pensions()
    {
        var (alex, sam, _) = await TwoPeopleAsync();
        int pensionId;
        await using (var db = Db())
            pensionId = (await TestData.AddPensionAsync(db, await db.People.SingleAsync(p => p.Id == alex), await TestData.AddProviderAsync(db))).Id;

        var switcher = Switcher(await app.ClientFor(UserId).GetAsync($"/People/{alex}/Pensions/{pensionId}/Statements"));

        Assert.Equal([$"Alex → /People/{alex}/Pensions *", $"Sam → /People/{sam}/Pensions"], switcher);
    }

    [DatabaseFact]
    public async Task The_error_page_gives_a_reference_to_find_in_the_logs()
    {
        // Anonymous, as an error can come before sign-in. The reference is the request's trace id (else its request id).
        var page = await app.ClientFor(null).GetAsync("/Error");
        Assert.Matches(@"<p class=""text-muted small"">Reference: <span class=""font-monospace"" title=""Find this in the logs to see what went wrong"">[0-9A-Za-z:]{8,}</span></p>", page.Html);
    }

    [DatabaseFact]
    public async Task Front_end_libraries_come_from_Common_Web_not_a_CDN()
    {
        var client = app.ClientFor(UserId);
        var page = (await client.GetAsync("/")).Html;
        Assert.DoesNotContain("cdn.", page);

        var libraries = System.Text.RegularExpressions.Regex.Matches(page, @"(?:src|href)=""(/_content/GreenHedges\.HomeServer\.Common\.Web/lib/[^""]+)""")
            .Select(m => m.Groups[1].Value).ToList();
        Assert.Contains(libraries, l => l.Contains("/lib/bootstrap/dist/css/bootstrap.min."));
        Assert.Contains(libraries, l => l.Contains("/lib/bootstrap/dist/js/bootstrap.bundle.min."));
        Assert.Contains(libraries, l => l.Contains("/lib/bootstrap-icons/font/bootstrap-icons.min."));
        foreach (var library in libraries)
            Assert.True((await client.GetAsync(library)).Status == System.Net.HttpStatusCode.OK, library);
    }
}
