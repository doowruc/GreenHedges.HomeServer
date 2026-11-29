using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace GreenHedges.HomeServer.Utilities.Tests.Infrastructure;

/// <summary>
/// Made-up South East Water statements, laid out like the real ones since mid-2020: as the lines the parser is given
/// (<see cref="Lines"/>), and as a PDF (<see cref="Pdf"/>) with the explanations down the left on the same rows as the
/// charges. Every figure is invented; each service's lines add up to its subtotal, and the subtotals to the total.
/// </summary>
public static class TestWaterStatement
{
    /// <summary>
    /// Over 31 March: 60 m³ read to read from 2 Nov 2030 to 2 May 2031 (181 days: 150 to 31 March, 31 from 1 April),
    /// so 49.72 and 10.28 m³; waste water 92.5% of each. Tap water £114.10 + £27.24 + £30.00 standing = £171.34; waste
    /// water £137.97 + £31.00 + £50.00 standing = £218.97; total £390.31.
    /// </summary>
    public static List<string> AprilSpanning() =>
    [
        "Visit: southeastwater.co.uk",
        "Your account number: 00000000-0",
        "Statement date: 10 May 31",
        "Period: 02 Nov 30 - 02 May 31",
        "Your recent payments (thanks!)",
        "01 Dec 30 £60.00",
        "Two for the 01 Jan 31 £60.00",
        "Account balance before this bill (02 Nov 30 - 02 May 31) £120.00 cr",
        "Your water meter readings",
        "Meter number: 00XX00000000 - Meter size: 15mm",
        "Reading Type Date Reading Water used",
        "Previous read",
        "02 Nov 30 1000 -",
        "(calculated)",
        "3",
        "Latest read 02 May 31 1060 60m",
        "Charge Type Unit Rate Charge",
        "Tap water",
        "3 3",
        "Usage Charge (02 Nov 30 - 31 Mar 31) 49.72m 229.48p per m £114.10",
        "3 3",
        "Usage Charge (01 Apr 31 - 02 May 31) 10.28m 265.00p per m £27.24",
        "Standing Charge (01 Apr 31 - 30 Sep 31) £30.00",
        "Subtotal £171.34",
        "Charge Type Unit Rate Charge",
        "Down the drain",
        "3 3",
        "Usage Charge (02 Nov 30 - 31 Mar 31) 45.99m 300.00p per m £137.97",
        "3 3",
        "Usage Charge (01 Apr 31 - 02 May 31) 9.51m 325.97p per m £31.00",
        "Standing Charge (01 Apr 31 - 30 Sep 31) £50.00",
        "Subtotal £218.97",
        "The calculation of your waste water charges includes an allowance to",
        "reflect that not all the tap water returns to the sewerage system. Your",
        "waste water is calculated at 92.5% of the water used.",
        "Total charges £390.31",
        "South East Water Ltd. Registered office: Example Road."
    ];

    /// <summary>Headings and other lines at their columns, and the explanations down the left, as the real ones.</summary>
    public static byte[] Pdf(IEnumerable<string> lines)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);
        var y = 800.0;
        foreach (var line in lines)
        {
            if (y < 40)
            {
                page = builder.AddPage(PageSize.A4);
                y = 800;
            }
            var heading = line is "Tap water" or "Down the drain";
            page.AddText(line, 7, new PdfPoint(heading ? 65 : 210, y), font);
            if (!heading) page.AddText("We charge for the water", 7, new PdfPoint(33, y), font);
            y -= 12;
        }
        return builder.Build();
    }
}
