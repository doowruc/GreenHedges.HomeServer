using System.Text.RegularExpressions;
using System.Net;
using GreenHedges.HomeServer.Presents.Tests.Infrastructure;

namespace GreenHedges.HomeServer.Presents.Tests.Pages;

/// <summary>What every page shares: the navbar and Bootstrap tooltips.</summary>
public class LayoutTests(AppFactory app) : DatabaseTest, IClassFixture<AppFactory>
{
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
    public async Task Signed_in_pages_have_the_menu_and_signed_out_pages_dont()
    {
        var page = await app.ClientFor(UserId).GetAsync("/");
        Assert.Contains("<a class=\"nav-link\" href=\"/\">Christmas</a>", page.Html);
        Assert.Contains("<a class=\"nav-link\" href=\"/History\">History</a>", page.Html);
        Assert.Contains("<a class=\"nav-link\" href=\"/Children\">Children</a>", page.Html);
        Assert.Contains("<a class=\"nav-link\" href=\"/Import\">Import</a>", page.Html);

        var signedOut = await app.ClientFor(null).GetAsync("/Account/SignedOut");
        Assert.Equal(HttpStatusCode.OK, signedOut.Status);
        Assert.DoesNotContain(">Children</a>", signedOut.Html);
    }

    [DatabaseFact]
    public async Task The_error_page_gives_a_reference_to_find_in_the_logs()
    {
        // Anonymous, as an error can come before sign-in. The reference is the request's trace id (else its request id).
        var page = await app.ClientFor(null).GetAsync("/Error");
        Assert.Matches(@"<p class=""text-muted small"">Reference: <span class=""font-monospace"" title=""Find this in the logs to see what went wrong"">[0-9A-Za-z:]{8,}</span></p>", page.Html);
    }
}
