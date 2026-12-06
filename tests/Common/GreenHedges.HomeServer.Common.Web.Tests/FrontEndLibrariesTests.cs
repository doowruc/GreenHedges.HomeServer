using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace GreenHedges.HomeServer.Common.Web.Tests;

/// <summary>The web apps' pages load their front-end libraries from Common.Web's copies (see its .csproj), never a CDN.</summary>
public class FrontEndLibrariesTests
{
    private static readonly string Root = FindRoot();
    private static readonly string CommonWeb = Path.Combine(Root, "src", "Common", "GreenHedges.HomeServer.Common.Web");

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GreenHedges.HomeServer.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Can't find the repository root.");
    }

    private static IEnumerable<string> Pages() =>
        Directory.EnumerateFiles(Path.Combine(Root, "src"), "*.cshtml", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") &&
                        !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));

    [Fact]
    public void No_page_loads_anything_from_a_CDN()
    {
        var offenders = Pages().Where(f => Regex.IsMatch(File.ReadAllText(f), @"<(script|link)\b[^>]*\b(src|href)=""(https?:)?//")).ToList();
        Assert.Empty(offenders);
    }

    [Fact]
    public void Every_library_a_page_uses_is_copied_at_build()
    {
        var copied = XDocument.Load(Path.Combine(CommonWeb, "GreenHedges.HomeServer.Common.Web.csproj"))
            .Descendants("FrontEndLibrary").SelectMany(e => e.Attribute("Include")!.Value.Split(';')).ToHashSet();
        var used = Pages().SelectMany(f => Regex.Matches(File.ReadAllText(f), @"~/_content/GreenHedges\.HomeServer\.Common\.Web/lib/([^""]+)""")
            .Select(m => m.Groups[1].Value)).Distinct().ToList();

        Assert.NotEmpty(used);
        Assert.All(used, library => Assert.Contains(library, copied));
        // And the build copied them (this project builds after Common.Web).
        Assert.All(copied, library => Assert.True(File.Exists(Path.Combine(CommonWeb, "wwwroot", "lib", library)), library));
    }

    [Fact]
    public void Every_package_is_pinned_and_locked()
    {
        var package = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(CommonWeb, "package.json")));
        var versions = package.RootElement.GetProperty("dependencies").EnumerateObject().ToList();
        Assert.NotEmpty(versions);
        // Exact versions, so a build gets what Dependabot last proposed and CI tested.
        Assert.All(versions, v => Assert.Matches(@"^\d+\.\d+\.\d+$", v.Value.GetString()));
        Assert.True(File.Exists(Path.Combine(CommonWeb, "package-lock.json")));
    }

    [Fact]
    public void Packages_install_scripts_never_run()
    {
        // For a plain npm install by hand too (.npmrc), not only the build's npm ci --ignore-scripts.
        Assert.Contains("ignore-scripts=true", File.ReadAllLines(Path.Combine(CommonWeb, ".npmrc")));
        Assert.Contains("--ignore-scripts", File.ReadAllText(Path.Combine(CommonWeb, "GreenHedges.HomeServer.Common.Web.csproj")));
    }

    [Fact]
    public void Dependabot_waits_a_week_before_proposing_a_version()
    {
        var config = File.ReadAllText(Path.Combine(Root, ".github", "dependabot.yml"));
        var ecosystems = Regex.Matches(config, @"package-ecosystem: (\S+)").Count;
        Assert.Equal(ecosystems, Regex.Matches(config, @"cooldown:\s+default-days: 7").Count);
        Assert.Contains("package-ecosystem: npm", config);
    }
}
