using System.Text.RegularExpressions;

namespace GreenHedges.HomeServer.Common.Web.Tests;

/// <summary>
/// Hover text goes on the text it explains, not on a block around it: a tooltip is centred on its element, so one on a
/// card's label or a table cell points at the middle of the block, away from the underlined text.
/// </summary>
public class TooltipPlacementTests
{
    private static readonly string Root = FindRoot();

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GreenHedges.HomeServer.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Can't find the repository root.");
    }

    [Fact]
    public void No_page_puts_a_title_on_a_block_element()
    {
        var block = new Regex(@"<(div|p|dt|dd|li|td|th|tr|h[1-6]|section|article|header|footer|ul|ol|dl|table|thead|tbody)\b[^>]*\btitle=");
        var offenders = Directory.EnumerateFiles(Path.Combine(Root, "src"), "*.cshtml", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") &&
                        !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .SelectMany(f => File.ReadLines(f).Select((line, i) => (f, line, i)))
            .Where(x => block.IsMatch(x.line))
            .Select(x => $"{Path.GetRelativePath(Root, x.f)}:{x.i + 1}")
            .ToList();

        Assert.Empty(offenders);
    }
}
