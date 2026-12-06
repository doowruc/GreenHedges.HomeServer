using System.Net;
using System.Text.RegularExpressions;
using GreenHedges.HomeServer.VehicleManager.Tests.Infrastructure;

namespace GreenHedges.HomeServer.VehicleManager.Tests.Pages;

public class LayoutTests(AppFactory app) : DatabaseTest, IClassFixture<AppFactory>
{
    [DatabaseFact]
    public async Task The_theme_choice_is_a_submenu_of_the_user_menu()
    {
        var page = (await app.ClientFor(UserId).GetAsync("/")).Html;
        var nav = Regex.Match(page, "<nav .*?</nav>", RegexOptions.Singleline).Value;

        // The account menu stays open for clicks inside, so Theme can expand in place.
        Assert.Matches(@"data-bs-toggle=""dropdown"" data-bs-auto-close=""outside"" data-bs-display=""static""[^>]*aria-label=""Account""", nav);
        // Left-aligned on a phone, where the collapsed menu bar puts the button on the left; right-aligned otherwise.
        Assert.Matches(@"aria-label=""Account""[^>]*>\s*<i class=""bi bi-person-circle""></i>\s*</button>\s*<ul class=""dropdown-menu dropdown-menu-sm-end"">", nav);
        var account = nav[nav.IndexOf("aria-label=\"Account\"", StringComparison.Ordinal)..];
        Assert.Matches(@"data-bs-toggle=""collapse""\s+data-bs-target=""#theme-options""[^>]*>\s*<i class=""bi bi-circle-half me-2"" id=""theme-icon""></i>Theme", account);
        var options = Regex.Match(account, @"<li class=""collapse"" id=""theme-options"">(.*?)</li>\s*<li><hr", RegexOptions.Singleline).Groups[1].Value;
        Assert.Equal(["light", "dark", "auto"], Regex.Matches(options, @"data-theme-value=""(\w+)""").Select(m => m.Groups[1].Value));

        // Nowhere else: no separate theme button in the menu bar.
        Assert.Equal(3, Regex.Matches(nav, "data-theme-value=").Count);
        Assert.DoesNotContain("Colour theme", nav);
    }

    [DatabaseFact]
    public async Task Titles_become_Bootstrap_tooltips_from_Common_Web()
    {
        var client = app.ClientFor(UserId);
        var page = (await client.GetAsync("/")).Html;
        // After Bootstrap's script, which it needs; the styles for its marks too.
        var script = Regex.Match(page, @"<script src=""(/_content/GreenHedges\.HomeServer\.Common\.Web/tooltips[^""]*\.js)""").Groups[1].Value;
        var styles = Regex.Match(page, @"<link rel=""stylesheet"" href=""(/_content/GreenHedges\.HomeServer\.Common\.Web/tooltips[^""]*\.css)""").Groups[1].Value;
        Assert.True(page.IndexOf("bootstrap.bundle.min.js", StringComparison.Ordinal) < page.IndexOf(script, StringComparison.Ordinal));

        Assert.Contains("new bootstrap.Tooltip(", await (await client.GetResponseAsync(script)).Content.ReadAsStringAsync());
        Assert.Contains(".has-tip {", await (await client.GetResponseAsync(styles)).Content.ReadAsStringAsync());
    }

    [DatabaseFact]
    public async Task Cancel_and_Back_in_forms_are_buttons_not_links()
    {
        int vehicleId;
        await using (var db = Db()) vehicleId = (await TestData.AddVehicleAsync(db)).Id;
        var client = app.ClientFor(UserId);
        foreach (var url in new[]
                 {
                     "/Owners/Create", "/Vehicles/Create", $"/Vehicles/Edit/{vehicleId}", $"/Vehicles/Delete/{vehicleId}",
                     $"/FuelLog/Create?vehicleId={vehicleId}", $"/Vehicles/{vehicleId}/Services/Create"
                 })
        {
            var html = (await client.GetAsync(url)).Html;
            var links = Regex.Matches(html, @"<a [^>]*>(?:Cancel|Back)</a>").Select(m => m.Value).ToList();
            Assert.NotEmpty(links);
            Assert.All(links, link => Assert.Contains("class=\"btn btn-outline-secondary\"", link));
        }
    }

    [DatabaseFact]
    public async Task Manage_menu_holds_the_list_pages_and_each_link_loads()
    {
        var client = app.ClientFor(UserId);
        var page = await client.GetAsync("/");
        var menu = Regex.Match(page.Html, @"dropdown-toggle[^>]*>Manage</button>\s*<ul class=""dropdown-menu"">(.*?)</ul>", RegexOptions.Singleline);
        Assert.True(menu.Success, "No Manage menu");

        var items = Regex.Matches(menu.Groups[1].Value, "<a [^>]*>([^<]+)</a>").Select(m => (Text: m.Groups[1].Value, Href: PageResponse.Href(m.Value))).ToList();
        Assert.Equal(["Vehicles", "Owners", "Fuel Brands", "Import", "Backup", "Restore"], items.Select(i => i.Text));
        Assert.Equal("/FuelBrands", items.Single(i => i.Text == "Fuel Brands").Href);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/Brands")).Status);   // the old address is gone
        foreach (var (text, href) in items)
            Assert.True(href is not null && (await client.GetAsync(href)).Status == HttpStatusCode.OK, $"{text} ({href}) doesn't load");

        // Only Dashboard, Fuel log and Insurance stay as top-level links.
        var topLevel = Regex.Matches(page.Html, @"<a class=""nav-link""[^>]*>([^<]+)</a>").Select(m => m.Groups[1].Value);
        Assert.Equal(["Dashboard", "Fuel Log", "Insurance"], topLevel);
        Assert.Matches(@"<a class=""nav-link"" href=""/FuelLog"">Fuel Log</a>", page.Html);
    }

    [DatabaseFact]
    public async Task Table_column_headers_are_title_case()
    {
        int vehicleId;
        await using (var db = Db())
        {
            vehicleId = (await TestData.AddVehicleAsync(db)).Id;
            await TestData.AddFillUpAsync(db, vehicleId, new DateOnly(2026, 1, 1), ("Shell", "Meadowbank"));
        }
        var client = app.ClientFor(UserId);
        var brands = await client.GetAsync("/FuelBrands");
        var pages = new[] { "/", "/FuelLog", $"/Vehicles/Details/{vehicleId}", "/Vehicles", "/Owners", "/FuelBrands", brands.RowLink("Shell", "Stations")! };

        foreach (var url in pages)
        {
            var headers = Regex.Matches((await client.GetAsync(url)).Text, "<th[^>]*>([^<]+)</th>").Select(m => m.Groups[1].Value.Trim()).ToList();
            Assert.True(headers.Count > 0, $"No table on {url}");
            foreach (var header in headers)
            {
                // Every word capitalised, including after "-" and "/" ("Fill-Ups", "£/Litre"); "p" (pence) is a unit.
                var words = Regex.Split(header, @"[\s/-]+").Where(w => w.Length > 0 && char.IsLetter(w[0]) && w != "p");
                Assert.True(words.All(w => char.IsUpper(w[0])), $"\"{header}\" on {url} isn't title case");
            }
        }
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

        // Bootstrap Icons' stylesheet loads its font relative to itself (fingerprinted or not, it's in the same folder).
        var icons = libraries.Single(l => l.Contains("/bootstrap-icons.min."));
        var font = System.Text.RegularExpressions.Regex.Match((await client.GetAsync(icons)).Html, @"url\(""?(?:\./)?fonts/(bootstrap-icons\.woff2)").Groups[1].Value;
        Assert.Equal("bootstrap-icons.woff2", font);
        Assert.Equal(System.Net.HttpStatusCode.OK, (await client.GetAsync(icons[..(icons.LastIndexOf('/') + 1)] + "fonts/" + font)).Status);
    }
}
