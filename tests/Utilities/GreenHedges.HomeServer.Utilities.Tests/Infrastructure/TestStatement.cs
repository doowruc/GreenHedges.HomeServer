using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace GreenHedges.HomeServer.Utilities.Tests.Infrastructure;

/// <summary>
/// Made-up British Gas statements, as the lines <c>StatementText</c> gives the parser (the sidebar already dropped),
/// laid out like the real ones: before 2026 (<see cref="Gas2024"/>…) and from 2026 (<see cref="Gas2026"/>…). Every
/// figure is invented, and each fuel's lines add up to its total. <see cref="Pdf"/> lays lines out on PDF pages.
/// </summary>
public static class TestStatement
{
    /// <summary>The header, up to "Your account in detail", with any summary lines (2026's VAT by rate) in it.</summary>
    public static string[] Header(params string[] summary) =>
    [
        "Supply address:",
        "1 Example Road, Sampleton, ZZ1 1ZZ",
        "Hello, we've prepared your energy statement for you",
        "Covering: 5 Mar 2030 - 4 Apr 2030",
        "Statement date: 5 Apr 2030",
        "Customer account number: A00000000",
        "Your account summary",
        "Your total energy costs (inc. VAT and any adjustments) -£ 106.40",
        "Payments +£ 150.00",
        .. summary,
        "Your new balance on 5 Apr 2030 Credit +£ 43.60",
        "Your monthly payment",
        "Your gas tariff: Example Fixed v1 Your electricity tariff: Example Fixed v2",
        "Payment method: Monthly Direct Debit Payment method: Monthly Direct Debit",
        "Tariff ends: 31 Dec 2030 Tariff ends: 30 Nov 2030",
        "Exit fee: £75.00 Exit fee: £60.00",
        "Annual estimates: Gas Annual estimates: Electricity",
        "Estimated annual cost: £1,000.00 Estimated annual cost: £2,000.00",
        "Your account in detail"
    ];

    /// <summary>
    /// Gas, before 2026: 37.1 m³ at a calorific value of 39.4 is 415.2 kWh, at 4.321p is £17.94; 30 days at 25.123p is
    /// £7.54. £25.48 in all.
    /// </summary>
    public static readonly string[] Gas2024 =
    [
        "Your gas usage",
        "Gas meter number: G0000000",
        "05 Mar 30 - 415.2 kWh at 4.321p per kWh £17.94",
        "04 Apr 30 Calculated for 37.1 gas units at 39.4 calorific value",
        "1000.0 - Actual read 05 Mar 30",
        "1037.1 - Estimated read 04 Apr 30",
        "06 Mar 30 - Standing charge £7.54",
        "04 Apr 30 Calculated for 30 days at 25.123p per day",
        "05 Mar 30 - Subtotal £25.48",
        "04 Apr 30",
        "Total gas costs (excluding VAT) £25.48"
    ];

    /// <summary>Electricity, before 2026: £61.50 + £15.00 − £0.65 of credits = £75.85.</summary>
    public static readonly string[] Electricity2024 =
    [
        "Your electricity usage",
        "Electricity meter number: E0000000",
        "05 Mar 30 - 300.0 kWh at 20.5p per kWh £61.50",
        "04 Apr 30 5000.0 - Initial read 05 Mar 30",
        "5300.0 - Actual read 04 Apr 30",
        "06 Mar 30 - Standing charge £15.00",
        "04 Apr 30 Calculated for 30 days at 50p per day",
        "Adjustments before VAT at 5%",
        "10 Mar 30 Peak Save Sunday Credit £0.40 CR",
        "17 Mar 30 Peak Save Sunday Credit £0.25 CR",
        "05 Mar 30 - Subtotal £75.85",
        "04 Apr 30",
        "Total electricity costs (excluding VAT) £75.85"
    ];

    /// <summary>Before 2026: the total, with the VAT on the second line of its range.</summary>
    public static readonly string[] Totals2024 =
    [
        "Your total energy costs (inc. VAT and any adjustments)",
        "05 Mar 30 - Gas and electricity costs £101.33",
        "04 Apr 30 Total VAT at 5% £5.07",
        "Total energy costs (including VAT) £106.40"
    ];

    /// <summary>From 2026, the summary's VAT, by rate ("-" is charged).</summary>
    public static readonly string[] Summary2026 = ["VAT at 0% £ 0.00", "VAT at 5% -£ 4.48"];

    /// <summary>
    /// Gas, from 2026: the period charged again (£17.94 + £7.54), less what an earlier statement charged for part of
    /// it (£12.00 CR, with its two notes), = £13.48.
    /// </summary>
    public static readonly string[] Gas2026 =
    [
        "Your gas usage",
        "Gas meter number: G0000000",
        "05 Mar 30 - 415.2 kWh at 4.321p per kWh £17.94",
        "04 Apr 30 Calculated for 37.1 gas units at 39.4 calorific value",
        "1000.0 - Actual read 05 Mar 30",
        "1037.1 - Actual read 04 Apr 30",
        "06 Mar 30 - Standing charge £7.54",
        "04 Apr 30 Calculated for 30 days at 25.123p per day",
        "Revised gas charges",
        "05 Mar 30 - Revised charges from previous statement(s) £12.00 CR",
        "20 Mar 30 You were previously charged £12.00",
        "This was revised to £9.50",
        "05 Mar 30 - Subtotal £13.48",
        "04 Apr 30",
        "Total gas costs (excl. VAT) £13.48"
    ];

    /// <summary>
    /// Electricity, from 2026, with the price and VAT changing on 31 March: £61.50, standing charge split £12.50 and
    /// £2.50, less £0.40 of credit = £76.10.
    /// </summary>
    public static readonly string[] Electricity2026 =
    [
        "Your electricity usage",
        "Electricity meter number: E0000000",
        "05 Mar 30 - 300.0 kWh at 20.5p per kWh £61.50",
        "04 Apr 30 5000.0 - Actual read 05 Mar 30",
        "5300.0 - Actual read 04 Apr 30",
        "06 Mar 30 - Standing charge £12.50",
        "30 Mar 30 Calculated for 25 days at 50p per day",
        "31 Mar 30 - Standing charge £2.50",
        "04 Apr 30* Calculated for 5 days at 50p per day",
        "* Your price changed on 31 Mar 30",
        "* The VAT rate changed to 0% on 31 Mar 30",
        "Adjustments before VAT",
        "10 Mar 30 Peak Save Sunday Credit £0.40 CR",
        "05 Mar 30 - Subtotal £76.10",
        "04 Apr 30",
        "Total electricity costs (excl. VAT) £76.10"
    ];

    /// <summary>From 2026: totals excluding VAT (the VAT is in the summary).</summary>
    public static readonly string[] Totals2026 =
    [
        "Your total energy costs (excl. VAT)",
        "05 Mar 30 - Gas and electricity costs £89.58",
        "04 Apr 30",
        "Total energy costs (excl. VAT) £89.58"
    ];

    public static readonly string[] Payments =
    [
        "Payments",
        "01 Apr 2030 Payment £150.00 CR",
        "Total payments £150.00 CR"
    ];

    /// <summary>The balance, which ends the detail, and the small print naming the supplier.</summary>
    public static readonly string[] Footer =
    [
        "Your new balance",
        "Your new balance on 05 Apr 2030 Credit £43.60",
        "British Gas is a trading name of British Gas Trading Limited. Registered in England and Wales."
    ];

    /// <summary>A whole statement: the header, the given sections, then the footer.</summary>
    public static List<string> Lines(string[] header, params string[][] sections) => [.. header, .. sections.SelectMany(s => s), .. Footer];

    public static List<string> Statement2024() => Lines(Header(), Gas2024, Electricity2024, Totals2024, Payments);

    public static List<string> Statement2026() => Lines(Header(Summary2026), Gas2026, Electricity2026, Totals2026, Payments);

    /// <summary>
    /// The statement with another statement date and period (its lines' dates stay as they are), as another of the
    /// account's statements: e.g. <c>Dated(Statement2024(), "5 May 2030", "5 Apr 2030 - 4 May 2030")</c>.
    /// </summary>
    public static List<string> Dated(List<string> lines, string statementDate, string covering) =>
        lines.Select(l => l.StartsWith("Statement date: ", StringComparison.Ordinal) ? $"Statement date: {statementDate}"
            : l.StartsWith("Covering: ", StringComparison.Ordinal) ? $"Covering: {covering}"
            : l).ToList();

    /// <summary>Where the sidebar's words go across the page in <see cref="Pdf"/>.</summary>
    public const double SidebarLeft = 450;

    /// <summary>
    /// A PDF of the lines on A4 pages (a new page at each null), one line a row from the top, with sidebar words on
    /// the same rows at <see cref="SidebarLeft"/>, as the real statements have.
    /// </summary>
    public static byte[] Pdf(IEnumerable<string?> lines, string sidebar = "Did you know?")
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);
        var y = 800.0;
        foreach (var line in lines)
        {
            if (line is null || y < 40)
            {
                page = builder.AddPage(PageSize.A4);
                y = 800;
                if (line is null) continue;
            }
            page.AddText(line, 8, new PdfPoint(40, y), font);
            page.AddText(sidebar, 8, new PdfPoint(SidebarLeft, y), font);
            y -= 14;
        }
        return builder.Build();
    }
}
