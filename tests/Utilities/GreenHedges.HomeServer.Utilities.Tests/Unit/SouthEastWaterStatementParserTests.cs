using GreenHedges.HomeServer.Utilities.Models;
using GreenHedges.HomeServer.Utilities.Services.Statements;
using GreenHedges.HomeServer.Utilities.Tests.Infrastructure;
using static GreenHedges.HomeServer.Utilities.Tests.Infrastructure.TestWaterStatement;

namespace GreenHedges.HomeServer.Utilities.Tests.Unit;

/// <summary>Reading South East Water's statements (made up, laid out like the real ones since mid-2020).</summary>
public class SouthEastWaterStatementParserTests
{
    private static readonly SouthEastWaterStatementParser Parser = new();

    private static DateOnly D(int year, int month, int day) => new(year, month, day);

    private static StatementContents Parse(List<string> lines)
    {
        var reading = Parser.Parse(lines);
        Assert.Empty(reading.Problems);
        return reading.Statement!;
    }

    private static List<StatementCharge> Of(StatementContents s, ChargeService service, ChargeKind kind) =>
        s.Charges.Where(c => c.Service == service && c.Kind == kind).ToList();

    [Fact]
    public void Its_statements_are_recognised_but_not_its_water_use_reports_or_other_suppliers()
    {
        Assert.True(Parser.Recognises(AprilSpanning()));
        Assert.False(Parser.Recognises(["southeastwater.co.uk", "Statement date: 10 May 31", "Your water use report"]));
        Assert.False(Parser.Recognises(TestStatement.Statement2024()));
    }

    [Fact]
    public void The_header_gives_the_statement_date_and_the_period_and_theres_no_vat_or_tariff()
    {
        var statement = Parse(AprilSpanning());

        Assert.Equal((Supplier.SouthEastWater, D(2031, 5, 10), D(2030, 11, 2), D(2031, 5, 2)),
            (statement.Supplier, statement.StatementDate, statement.CoveringFrom, statement.CoveringTo));
        Assert.Empty(statement.Vat);
        Assert.Empty(statement.Tariffs);
    }

    [Fact]
    public void Each_services_usage_is_in_m3_at_its_rate_and_a_period_split_at_31_March_runs_read_to_read()
    {
        var statement = Parse(AprilSpanning());

        var tap = Of(statement, ChargeService.TapWater, ChargeKind.Usage);
        // The first part ends where the second starts, as every usage line runs read to read.
        Assert.Equal([(D(2030, 11, 2), D(2031, 4, 1), 49.72m, 229.48m, 114.10m), (D(2031, 4, 1), D(2031, 5, 2), 10.28m, 265.00m, 27.24m)],
            tap.Select(c => (c.From, c.To, c.Units!.Value, c.UnitRate!.Value, c.Amount)));
        Assert.All(tap, c => Assert.Equal(UtilityType.Water, c.Utility));
        Assert.Equal([45.99m, 9.51m], Of(statement, ChargeService.WasteWater, ChargeKind.Usage).Select(c => c.Units!.Value));
    }

    [Fact]
    public void A_standing_charge_is_a_lump_for_its_months_and_its_daily_share_is_worked_out()
    {
        var standing = Of(Parse(AprilSpanning()), ChargeService.TapWater, ChargeKind.StandingCharge).Single();

        // 1 April to 30 September: 183 days.
        Assert.Equal((D(2031, 4, 1), D(2031, 9, 30), 30m, 183, 16.393m),
            (standing.From, standing.To, standing.Amount, standing.Days!.Value, standing.StandingCharge!.Value));
    }

    [Fact]
    public void The_subtotals_total_and_waste_water_share_are_read()
    {
        var statement = Parse(AprilSpanning());

        Assert.Equal(390.31m, statement.FuelTotals[UtilityType.Water]);
        Assert.Equal(new Dictionary<ChargeService, decimal> { [ChargeService.TapWater] = 171.34m, [ChargeService.WasteWater] = 218.97m }, statement.ServiceTotals);
        Assert.Equal(92.5m, statement.ReturnToSewer);
    }

    [Fact]
    public void Tap_waters_usage_runs_from_the_previous_read_to_the_latest_and_a_calculated_read_is_an_estimate()
    {
        var tap = Of(Parse(AprilSpanning()), ChargeService.TapWater, ChargeKind.Usage);

        Assert.Equal(new MeterRead(1000m, D(2030, 11, 2), ReadKind.Estimated), tap[0].StartRead);
        Assert.Equal(new MeterRead(1060m, D(2031, 5, 2), ReadKind.Actual), tap[^1].EndRead);
        Assert.Null(tap[0].EndRead);
    }

    [Fact]
    public void A_read_can_be_on_one_line_calculated_or_not()
    {
        var lines = AprilSpanning();
        lines[lines.IndexOf("Previous read")] = "Previous reading 02 Nov 30 1000 -";
        lines.Remove("02 Nov 30 1000 -");
        lines.Remove("(calculated)");
        lines[lines.IndexOf("Latest read 02 May 31 1060 60m")] = "Latest read (calculated) 02 May 31 1060 60m";

        var tap = Of(Parse(lines), ChargeService.TapWater, ChargeKind.Usage);

        Assert.Equal((ReadKind.Actual, ReadKind.Estimated), (tap[0].StartRead!.Kind, tap[^1].EndRead!.Kind));
    }

    [Fact]
    public void The_payments_since_the_last_statement_are_money_into_the_account()
    {
        var payments = Parse(AprilSpanning()).Charges.Where(c => c.Kind == ChargeKind.Payment).ToList();

        Assert.Equal([(D(2030, 12, 1), -60m), (D(2031, 1, 1), -60m)], payments.Select(p => (p.From, p.Amount)));
        Assert.All(payments, p => Assert.Null(p.Utility));
    }

    [Fact]
    public void A_line_it_doesnt_know_is_kept_as_other_in_its_service()
    {
        var lines = AprilSpanning();
        lines.Insert(lines.IndexOf("Subtotal £171.34"), "Something new £1.00");

        var other = Parse(lines).Charges.Single(c => c.Kind == ChargeKind.Other);

        Assert.Equal(("Something new", ChargeService.TapWater, 1m), (other.Description, other.Service!.Value, other.Amount));
    }

    [Fact]
    public void Without_its_period_date_or_total_there_is_no_statement()
    {
        var reading = Parser.Parse(AprilSpanning().Where(l => !l.StartsWith("Period:") && !l.StartsWith("Total charges")).ToList());

        Assert.Null(reading.Statement);
        Assert.Equal(2, reading.Problems.Count);
    }

    [Fact]
    public void A_whole_pdf_is_read_with_the_explanations_down_the_left_left_out_and_passes_its_checks()
    {
        var reading = StatementReader.Read(Pdf(AprilSpanning()));

        Assert.True(reading.CanImport, string.Join(" ", reading.Problems));
        Assert.Empty(reading.Warnings);
        Assert.Equal(Supplier.SouthEastWater, reading.Statement!.Supplier);
        Assert.Equal(8, reading.Statement.Charges.Count);
    }
}
