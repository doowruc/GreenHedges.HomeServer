using GreenHedges.HomeServer.Utilities.Models;
using GreenHedges.HomeServer.Utilities.Services.Statements;
using static GreenHedges.HomeServer.Utilities.Tests.Infrastructure.TestStatement;

namespace GreenHedges.HomeServer.Utilities.Tests.Unit;

/// <summary>Reading British Gas's statements from their lines (made up, laid out like the real ones).</summary>
public class BritishGasStatementParserTests
{
    private static readonly BritishGasStatementParser Parser = new();

    private static StatementContents Parse(List<string> lines)
    {
        var reading = Parser.Parse(lines);
        Assert.Empty(reading.Problems);
        return reading.Statement!;
    }

    private static DateOnly D(int year, int month, int day) => new(year, month, day);

    private static StatementCharge Single(StatementContents statement, UtilityType utility, ChargeKind kind) =>
        statement.Charges.Single(c => c.Utility == utility && c.Kind == kind);

    [Fact]
    public void Its_own_statements_are_recognised_and_others_arent()
    {
        Assert.True(Parser.Recognises(Statement2024()));
        Assert.False(Parser.Recognises(["Covering: 5 Mar 2030 - 4 Apr 2030", "Another Energy Ltd"]));
        Assert.False(Parser.Recognises(["British Gas", "Something else"]));
    }

    [Fact]
    public void The_header_gives_the_period_the_statement_date_and_each_fuels_tariff()
    {
        var statement = Parse(Statement2024());

        Assert.Equal(Supplier.BritishGas, statement.Supplier);
        Assert.Equal((D(2030, 4, 5), D(2030, 3, 5), D(2030, 4, 4)), (statement.StatementDate, statement.CoveringFrom, statement.CoveringTo));
        Assert.Equal(
        [
            new StatementTariff(UtilityType.Gas, "Example Fixed v1", D(2030, 12, 31), 75m),
            new StatementTariff(UtilityType.Electricity, "Example Fixed v2", D(2030, 11, 30), 60m)
        ], statement.Tariffs);
    }

    [Fact]
    public void An_energy_charge_runs_read_to_read_with_its_kwh_rate_gas_units_and_reads()
    {
        var gas = Single(Parse(Statement2024()), UtilityType.Gas, ChargeKind.Usage);

        Assert.Equal((D(2030, 3, 5), D(2030, 4, 4), 17.94m), (gas.From, gas.To, gas.Amount));
        Assert.Equal((415.2m, 4.321m), (gas.Units, gas.UnitRate));
        Assert.Equal((37.1m, 39.4m), (gas.GasUnits, gas.PrintedCalorificValue));
        Assert.Equal(new MeterRead(1000.0m, D(2030, 3, 5), ReadKind.Actual), gas.StartRead);
        Assert.Equal(new MeterRead(1037.1m, D(2030, 4, 4), ReadKind.Estimated), gas.EndRead);
    }

    [Fact]
    public void A_read_can_follow_the_end_date_on_the_same_line()
    {
        var electricity = Single(Parse(Statement2024()), UtilityType.Electricity, ChargeKind.Usage);

        Assert.Equal(new MeterRead(5000.0m, D(2030, 3, 5), ReadKind.Initial), electricity.StartRead);
        Assert.Equal(new MeterRead(5300.0m, D(2030, 4, 4), ReadKind.Actual), electricity.EndRead);
        Assert.Null(electricity.GasUnits);
    }

    [Fact]
    public void Gas_kwh_give_the_calorific_value_they_were_worked_out_with()
    {
        var gas = Single(Parse(Statement2024()), UtilityType.Gas, ChargeKind.Usage);

        // 415.2 × 3.6 ÷ (37.1 × 1.02264): the printed 39.4 is rounded.
        Assert.Equal(39.397m, gas.CalorificValue);
    }

    [Fact]
    public void A_standing_charge_counts_both_ends_with_its_days_and_rate()
    {
        var standing = Single(Parse(Statement2024()), UtilityType.Gas, ChargeKind.StandingCharge);

        Assert.Equal((D(2030, 3, 6), D(2030, 4, 4), 7.54m, 30, 25.123m),
            (standing.From, standing.To, standing.Amount, standing.Days, standing.StandingCharge));
    }

    [Fact]
    public void Adjustments_are_credits_on_their_day()
    {
        var credits = Parse(Statement2024()).Charges.Where(c => c.Kind == ChargeKind.Credit).ToList();

        Assert.Equal([(UtilityType.Electricity, D(2030, 3, 10), D(2030, 3, 10), -0.40m), (UtilityType.Electricity, D(2030, 3, 17), D(2030, 3, 17), -0.25m)],
            credits.Select(c => (c.Utility!.Value, c.From, c.To, c.Amount)));
        Assert.Equal("Peak Save Sunday Credit", credits[0].Description);
    }

    [Fact]
    public void Subtotals_and_the_overall_costs_arent_charges_but_each_fuels_total_and_the_vat_are_read()
    {
        var statement = Parse(Statement2024());

        Assert.Equal(7, statement.Charges.Count);
        Assert.DoesNotContain(statement.Charges, c => c.Description.Contains("total", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(new Dictionary<UtilityType, decimal> { [UtilityType.Gas] = 25.48m, [UtilityType.Electricity] = 75.85m }, statement.FuelTotals);
        Assert.Equal([new StatementVat(5m, 5.07m)], statement.Vat);
    }

    [Fact]
    public void Payments_are_money_into_the_account_and_refunds_out_of_it_for_no_one_utility()
    {
        var statement = Parse(Lines(Header(), Gas2024, Electricity2024, Totals2024,
            ["Payments", "21 Mar 2030 Refund £80.00", "01 Apr 2030 Payment £150.00 CR", "Total payments £70.00 CR"]));

        Assert.Equal([("Refund", D(2030, 3, 21), 80m), ("Payment", D(2030, 4, 1), -150m)],
            statement.Charges.Where(c => c.Kind == ChargeKind.Payment).Select(c => (c.Description, c.From, c.Amount)));
        Assert.All(statement.Charges.Where(c => c.Kind == ChargeKind.Payment), c => Assert.Null(c.Utility));
    }

    [Fact]
    public void From_2026_the_vat_is_read_from_the_summary_by_rate()
    {
        var statement = Parse(Statement2026());

        Assert.Equal([new StatementVat(0m, 0m), new StatementVat(5m, 4.48m)], statement.Vat);
        Assert.Equal(new Dictionary<UtilityType, decimal> { [UtilityType.Gas] = 13.48m, [UtilityType.Electricity] = 76.10m }, statement.FuelTotals);
    }

    [Fact]
    public void A_vat_change_is_read_for_its_fuel_and_a_charge_split_at_it_keeps_its_dates()
    {
        var statement = Parse(Statement2026());

        Assert.Equal([new VatChange(UtilityType.Electricity, D(2030, 3, 31), 0m)], statement.VatChanges);
        Assert.Equal([(D(2030, 3, 6), D(2030, 3, 30), 25), (D(2030, 3, 31), D(2030, 4, 4), 5)],
            statement.Charges.Where(c => c is { Utility: UtilityType.Electricity, Kind: ChargeKind.StandingCharge })
                .Select(c => (c.From, c.To, c.Days!.Value)));
    }

    [Fact]
    public void From_2026_a_revision_is_one_credit_for_what_was_charged_before_and_its_notes_arent_charges()
    {
        var statement = Parse(Statement2026());

        var revision = Single(statement, UtilityType.Gas, ChargeKind.Cancellation);
        Assert.Equal(("Revised charges from previous statement(s)", D(2030, 3, 5), D(2030, 3, 20), -12m),
            (revision.Description, revision.From, revision.To, revision.Amount));
        Assert.Equal(3, statement.Charges.Count(c => c.Utility == UtilityType.Gas));
    }

    [Fact]
    public void Before_2026_a_revision_cancels_each_charge_and_charges_it_again_from_the_meter_read()
    {
        string[] revisedGas =
        [
            "Your gas usage",
            "01 Feb 30 - Cancelled energy charge from previous statement(s) £20.00 CR",
            "01 Mar 30",
            "01 Feb 30 - Revised charge based on meter read £25.00",
            "01 Mar 30 500.0 kWh at 5p per kWh",
            "Calculated for 44.7 gas units at 39.4 calorific value",
            "900.0 - Actual read 01 Feb 30",
            "944.7 - Actual read 01 Mar 30",
            "1 Feb 30 - Cancelled standing charge from previous statement(s) £7.00 CR",
            "1 Mar 30 28 days at 25p per day",
            "02 Feb 30 - Standing charge £7.00",
            "01 Mar 30 Calculated for 28 days at 25p per day",
            "01 Feb 30 - Subtotal £5.00",
            "01 Mar 30",
            "Total gas costs (excluding VAT) £5.00"
        ];

        var gas = Parse(Lines(Header(), revisedGas, Footer)).Charges;

        Assert.Equal(
        [
            (ChargeKind.Cancellation, D(2030, 2, 1), D(2030, 3, 1), -20m, null, null),
            (ChargeKind.Usage, D(2030, 2, 1), D(2030, 3, 1), 25m, 500m, null),
            (ChargeKind.Cancellation, D(2030, 2, 1), D(2030, 3, 1), -7m, null, 28),
            (ChargeKind.StandingCharge, D(2030, 2, 2), D(2030, 3, 1), 7m, null, 28)
        ], gas.Select(c => (c.Kind, c.From, c.To, c.Amount, c.Units, c.Days)));
        Assert.Equal((44.7m, ReadKind.Actual, ReadKind.Actual), (gas[1].GasUnits, gas[1].StartRead!.Kind, gas[1].EndRead!.Kind));
    }

    [Fact]
    public void A_fuel_total_can_be_a_credit()
    {
        string[] creditGas =
        [
            "Your gas usage",
            "01 Feb 30 - Cancelled energy charge from previous statement(s) £20.00 CR",
            "01 Mar 30",
            "01 Feb 30 - Revised charge based on meter read £16.40",
            "01 Mar 30 328.0 kWh at 5p per kWh",
            "Total gas costs (excluding VAT) £3.60 CR"
        ];

        Assert.Equal(-3.60m, Parse(Lines(Header(), creditGas)).FuelTotals[UtilityType.Gas]);
    }

    [Fact]
    public void A_line_with_an_amount_it_doesnt_know_is_kept_as_other()
    {
        string[] gas = ["Your gas usage", "10 Mar 30 Something new £1.00", "Total gas costs (excluding VAT) £1.00"];

        var other = Parse(Lines(Header(), gas)).Charges.Single();

        Assert.Equal((ChargeKind.Other, "Something new", 1m), (other.Kind, other.Description, other.Amount));
    }

    [Fact]
    public void Wording_differences_in_the_text_are_tolerated()
    {
        // Single-digit days, an asterisk on a date, thousands separators.
        string[] gas =
        [
            "Your gas usage",
            "1 Mar 30 - 1,234.5 kWh at 4.5p per kWh £55.55",
            "1 Apr 30* Calculated for 1,103.4 gas units at 39.4 calorific value",
            "Total gas costs (excluding VAT) £55.55"
        ];

        var charge = Parse(Lines(Header(), gas)).Charges.Single();

        Assert.Equal((D(2030, 3, 1), D(2030, 4, 1), 1234.5m, 1103.4m), (charge.From, charge.To, charge.Units, charge.GasUnits));
    }

    [Fact]
    public void A_charge_whose_range_has_no_end_date_is_a_problem()
    {
        string[] gas = ["Your gas usage", "05 Mar 30 - Standing charge £7.54", "Calculated for 30 days at 25.123p per day", "Total gas costs (excluding VAT) £7.54"];

        var reading = Parser.Parse(Lines(Header(), gas));

        Assert.Contains(reading.Problems, p => p.Contains("Standing charge") && p.Contains("no end date"));
    }

    [Fact]
    public void Without_its_period_or_date_there_is_no_statement()
    {
        var reading = Parser.Parse(Statement2024().Where(l => !l.StartsWith("Covering:") && !l.StartsWith("Statement date:")).ToList());

        Assert.Null(reading.Statement);
        Assert.Equal(2, reading.Problems.Count);
    }
}
