using System.Text;
using System.Text.RegularExpressions;
using UglyToad.PdfPig;

namespace GreenHedges.HomeServer.Utilities.Services.Statements;

/// <summary>A word on a page: its text, where it starts across the page and the baseline it sits on (PDF points, from the bottom).</summary>
public sealed record PageWord(string Text, double Left, double Baseline);

/// <summary>
/// A statement PDF's words and where they are, read with PdfPig. <see cref="Lines(Func{IReadOnlyList{PageWord}, IEnumerable{PageWord}})"/>
/// turns them into lines of text, keeping the words the parser chooses from each, as a statement's page can have a
/// column of other text (a sidebar) whose words sit on the same lines as its charges. Where that column is, is the
/// supplier's layout, so the parser says.
/// </summary>
public sealed partial class StatementText
{
    /// <summary>Words this close in height (points) share a line.</summary>
    private const double SameLine = 2.0;

    private readonly IReadOnlyList<IReadOnlyList<PageWord>> _pages;

    public StatementText(IReadOnlyList<IReadOnlyList<PageWord>> pages) => _pages = pages;

    /// <summary>Reads a PDF's words, page by page. Throws if it isn't a PDF PdfPig can open.</summary>
    public static StatementText Read(byte[] pdf)
    {
        using var document = PdfDocument.Open(pdf);
        var pages = document.GetPages()
            .Select(page => (IReadOnlyList<PageWord>)page.GetWords()
                .Where(w => w.Letters.Count > 0)
                .Select(w => new PageWord(w.Text, w.BoundingBox.Left, w.Letters[0].StartBaseLine.Y))
                .ToList())
            .ToList();
        return new StatementText(pages);
    }

    /// <summary>
    /// Each page's lines, top to bottom, then the next page's: the words that start left of
    /// <paramref name="cutOff"/> (all of them when null), grouped by baseline, left to right, and normalised.
    /// Lines left empty are dropped.
    /// </summary>
    public List<string> Lines(double? cutOff = null) => Lines(line => line.Where(w => cutOff is not { } x || w.Left < x));

    /// <summary>
    /// Each page's lines, top to bottom, then the next page's: all the words grouped by baseline, left to right; of
    /// each line, the words <paramref name="keep"/> chooses (given them left to right), normalised. Lines left empty
    /// are dropped.
    /// </summary>
    public List<string> Lines(Func<IReadOnlyList<PageWord>, IEnumerable<PageWord>> keep)
    {
        var lines = new List<string>();
        foreach (var page in _pages)
        {
            var line = new List<PageWord>();
            foreach (var word in page.OrderByDescending(w => w.Baseline))
            {
                if (line.Count > 0 && line[0].Baseline - word.Baseline > SameLine)
                {
                    Add(line);
                    line.Clear();
                }
                line.Add(word);
            }
            Add(line);
        }
        return lines;

        void Add(List<PageWord> line)
        {
            var text = Normalise(string.Join(' ', keep(line.OrderBy(w => w.Left).ToList()).Select(w => w.Text)));
            if (text.Length > 0) lines.Add(text);
        }
    }

    /// <summary>
    /// Ligatures and other compatibility characters as plain letters (NFKC: "ﬁ" as "fi"), and runs of white space
    /// (non-breaking spaces too) as one space, trimmed.
    /// </summary>
    public static string Normalise(string text) => WhiteSpace().Replace(text.Normalize(NormalizationForm.FormKC), " ").Trim();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhiteSpace();
}
