using GreenHedges.HomeServer.Utilities.Models;
using GreenHedges.HomeServer.Utilities.Services.Statements;
using GreenHedges.HomeServer.Utilities.Tests.Infrastructure;

namespace GreenHedges.HomeServer.Utilities.Tests.Unit;

/// <summary>Reading a statement PDF's text (PDFs built in the test), and the whole reading of one.</summary>
public class StatementTextTests
{
    [Fact]
    public void Words_on_the_same_baseline_make_a_line_left_to_right_top_to_bottom()
    {
        var text = new StatementText([[
            new PageWord("£7.54", 300, 700), new PageWord("Standing", 60, 700), new PageWord("charge", 100, 700.8),
            new PageWord("Later", 60, 680)
        ]]);

        Assert.Equal(["Standing charge £7.54", "Later"], text.Lines());
    }

    [Fact]
    public void Words_from_the_cut_off_across_are_dropped_and_lines_left_empty_go()
    {
        var text = new StatementText([[
            new PageWord("Payment", 60, 700), new PageWord("Did", 420, 700), new PageWord("know?", 470, 690)
        ]]);

        Assert.Equal(["Payment"], text.Lines(cutOff: 400));
        Assert.Equal(["Payment Did", "know?"], text.Lines());
    }

    [Fact]
    public void Pages_follow_each_other()
    {
        var text = new StatementText([[new PageWord("One", 60, 100)], [new PageWord("Two", 60, 800)]]);

        Assert.Equal(["One", "Two"], text.Lines());
    }

    [Fact]
    public void Ligatures_and_odd_spaces_are_normalised()
    {
        // "ﬁ" and "ﬀ" as the statements have them, a non-breaking space and a run of spaces.
        Assert.Equal("calorific value tariff", StatementText.Normalise(" caloriﬁc value  tariﬀ "));
    }

    [Fact]
    public void A_pdfs_words_are_read_with_where_they_are()
    {
        var text = StatementText.Read(TestStatement.Pdf(["Covering: 5 Mar 2030 - 4 Apr 2030", "05 Mar 30 - Standing charge £7.54"]));

        Assert.Equal(["Covering: 5 Mar 2030 - 4 Apr 2030", "05 Mar 30 - Standing charge £7.54"], text.Lines(cutOff: 400));
        Assert.Contains("Did you know?", text.Lines()[0]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_whole_statement_pdf_is_read_and_passes_its_checks(bool from2026)
    {
        var lines = from2026 ? TestStatement.Statement2026() : TestStatement.Statement2024();
        // Over two pages, the second starting at electricity, with a sidebar on every line.
        var split = lines.IndexOf("Your electricity usage");
        var pdf = TestStatement.Pdf([.. lines[..split], null, .. lines[split..]], sidebar: "You're using less £9.99");

        var reading = StatementReader.Read(pdf);

        Assert.True(reading.CanImport, string.Join(" ", reading.Problems));
        Assert.Empty(reading.Warnings);
        Assert.Equal(2, reading.Statement!.FuelTotals.Count);
        Assert.Equal(from2026 ? 13.48m : 25.48m, reading.Statement.FuelTotals[UtilityType.Gas]);
    }

    [Fact]
    public void A_file_that_isnt_a_pdf_cant_be_read()
    {
        var reading = StatementReader.Read("not a PDF"u8.ToArray());

        Assert.Null(reading.Statement);
        Assert.Equal(["It isn't a PDF that can be read."], reading.Problems);
    }

    [Fact]
    public void A_pdf_from_a_supplier_it_doesnt_know_cant_be_read()
    {
        var reading = StatementReader.Read(TestStatement.Pdf(["Another Energy Ltd", "Covering: 5 Mar 2030 - 4 Apr 2030"]));

        Assert.Equal(["It isn't a statement from a supplier this app can read."], reading.Problems);
    }

    [Fact]
    public void A_statement_with_a_date_that_cant_be_is_refused_not_a_failure()
    {
        var lines = TestStatement.Statement2024();
        lines[lines.IndexOf("10 Mar 30 Peak Save Sunday Credit £0.40 CR")] = "31 Feb 30 Peak Save Sunday Credit £0.40 CR";

        var reading = StatementReader.Read(TestStatement.Pdf(lines));

        Assert.Null(reading.Statement);
        Assert.StartsWith("Part of it couldn't be read", Assert.Single(reading.Problems));
    }

    [Fact]
    public void A_statement_that_doesnt_add_up_cant_be_imported()
    {
        var lines = TestStatement.Statement2024();
        lines.Remove("06 Mar 30 - Standing charge £7.54");
        lines.Remove("04 Apr 30 Calculated for 30 days at 25.123p per day");

        var reading = StatementReader.Read(TestStatement.Pdf(lines));

        Assert.False(reading.CanImport);
        Assert.Contains(reading.Problems, p => p.StartsWith("Gas's lines add up to £17.94"));
    }

    [Fact]
    public void A_parser_can_choose_each_lines_words_by_where_they_are()
    {
        var text = new StatementText([[
            new PageWord("Explanation", 33, 700), new PageWord("Usage", 210, 700), new PageWord("£1.00", 500, 700),
            new PageWord("Tap", 65, 680), new PageWord("water", 90, 680)
        ]]);

        Assert.Equal(["Usage £1.00", "Tap water"], text.Lines(line => line.Where(w => w.Left >= 200 || line[0].Left >= 50)));
    }
}
