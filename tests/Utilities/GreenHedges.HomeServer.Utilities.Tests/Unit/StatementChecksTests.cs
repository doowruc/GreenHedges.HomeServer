using GreenHedges.HomeServer.Utilities.Models;
using GreenHedges.HomeServer.Utilities.Services.Statements;

namespace GreenHedges.HomeServer.Utilities.Tests.Unit;

/// <summary>The checks on a statement as read: problems stop it being imported, warnings are only shown.</summary>
public class StatementChecksTests
{
    private static readonly DateOnly From = new(2030, 3, 5), To = new(2030, 4, 4);

    private static StatementContents Statement(IReadOnlyDictionary<UtilityType, decimal> totals, params StatementCharge[] charges) =>
        new(Supplier.BritishGas, To, From, To, [], charges, totals, [], []);

    private static StatementCharge Energy(UtilityType utility, decimal amount, decimal kwh, decimal rate, decimal? gasUnits = null, decimal? cv = null) =>
        new(utility, ChargeKind.Usage, "Energy", From, To, amount, Units: kwh, UnitRate: rate, GasUnits: gasUnits, PrintedCalorificValue: cv);

    private static StatementCharge Standing(UtilityType utility, decimal amount, int days, decimal rate) =>
        new(utility, ChargeKind.StandingCharge, "Standing charge", From, To, amount, Days: days, StandingCharge: rate);

    private static Dictionary<UtilityType, decimal> Totals(decimal gas) => new() { [UtilityType.Gas] = gas };

    [Fact]
    public void A_statement_whose_lines_add_up_has_no_problems_or_warnings()
    {
        var (problems, warnings) = StatementChecks.Check(Statement(Totals(25.48m),
            Energy(UtilityType.Gas, 17.94m, 415.2m, 4.321m, 37.1m, 39.4m), Standing(UtilityType.Gas, 7.54m, 30, 25.123m)));

        Assert.Empty(problems);
        Assert.Empty(warnings);
    }

    [Fact]
    public void Lines_that_dont_add_up_to_their_total_are_a_problem()
    {
        var (problems, _) = StatementChecks.Check(Statement(Totals(25.48m), Energy(UtilityType.Gas, 17.94m, 415.2m, 4.321m)));

        Assert.Equal(["Gas's lines add up to £17.94, but its total is £25.48: a line wasn't read, or was misread."], problems);
    }

    [Fact]
    public void Credits_and_cancellations_count_against_the_total()
    {
        var (problems, _) = StatementChecks.Check(Statement(Totals(-3.60m),
            new StatementCharge(UtilityType.Gas, ChargeKind.Cancellation, "Cancelled", From, To, -20m),
            Energy(UtilityType.Gas, 16.40m, 328m, 5m)));

        Assert.Empty(problems);
    }

    [Fact]
    public void Payments_arent_any_fuels()
    {
        var (problems, _) = StatementChecks.Check(Statement(Totals(17.94m),
            Energy(UtilityType.Gas, 17.94m, 415.2m, 4.321m),
            new StatementCharge(null, ChargeKind.Payment, "Payment", To, To, -150m)));

        Assert.Empty(problems);
    }

    [Fact]
    public void A_fuel_with_lines_but_no_total_and_a_statement_with_no_totals_are_problems()
    {
        Assert.Contains("Electricity has lines but no total.",
            StatementChecks.Check(Statement(Totals(0m), Energy(UtilityType.Electricity, 61.50m, 300m, 20.5m))).Problems);
        Assert.Contains("No total was found.", StatementChecks.Check(Statement(new Dictionary<UtilityType, decimal>())).Problems);
    }

    [Theory]
    [InlineData(17.95, false)] // 415.2 × 4.321p = £17.941: a penny off is rounding
    [InlineData(17.96, false)] // two
    [InlineData(17.97, true)]  // three is more than rounding
    public void A_lines_amount_more_than_two_pence_from_its_quantity_at_its_rate_is_flagged(double amount, bool flagged)
    {
        var (_, warnings) = StatementChecks.Check(Statement(Totals((decimal)amount), Energy(UtilityType.Gas, (decimal)amount, 415.2m, 4.321m)));

        Assert.Equal(flagged, warnings.Any(w => w.Contains("415.2 kWh at 4.321p comes to £17.94")));
    }

    [Fact]
    public void A_standing_charge_is_checked_the_same_way_and_a_credits_size_is_what_counts()
    {
        var (_, warnings) = StatementChecks.Check(Statement(Totals(-7.54m - 8m),
            new StatementCharge(UtilityType.Gas, ChargeKind.Cancellation, "Cancelled standing charge", From, To, -7.54m, Days: 30, StandingCharge: 25.123m),
            Standing(UtilityType.Gas, -8m, 30, 25.123m)));

        Assert.Single(warnings);
        Assert.Contains("30 days at 25.123p comes to £7.54, but it's £8.00", warnings[0]);
    }

    [Fact]
    public void A_gas_lines_kwh_far_from_its_m3_at_the_printed_calorific_value_is_flagged()
    {
        // 37.1 m³ at 39.4 is 415.2 kWh; 430 would be a calorific value of about 40.8.
        var (_, warnings) = StatementChecks.Check(Statement(Totals(18.58m), Energy(UtilityType.Gas, 18.58m, 430m, 4.321m, 37.1m, 39.4m)));

        Assert.Single(warnings);
        Assert.Contains("calorific value of 40.801, but 39.4 is printed", warnings[0]);
    }

    [Fact]
    public void Lines_of_a_kind_it_doesnt_know_or_without_their_quantities_are_flagged()
    {
        var (_, warnings) = StatementChecks.Check(Statement(Totals(3m),
            new StatementCharge(UtilityType.Gas, ChargeKind.Other, "Something new", From, From, 1m),
            new StatementCharge(UtilityType.Gas, ChargeKind.Usage, "Energy", From, To, 1m),
            new StatementCharge(UtilityType.Gas, ChargeKind.StandingCharge, "Standing charge", From, To, 1m)));

        Assert.Equal(3, warnings.Count);
        Assert.Contains("isn't a kind of line this app knows", warnings[0]);
        Assert.Contains("has no kWh at a rate", warnings[1]);
        Assert.Contains("has no days at a rate", warnings[2]);
    }

    private static StatementCharge Water(ChargeService service, ChargeKind kind, decimal amount, decimal? units = null, decimal? rate = null) =>
        new(UtilityType.Water, kind, kind.ToString(), From, To, amount, Units: units, UnitRate: rate, Service: service);

    private static StatementContents WaterStatement(decimal total, Dictionary<ChargeService, decimal> subtotals, decimal? share, params StatementCharge[] charges) =>
        new(Supplier.SouthEastWater, To, From, To, [], charges, new Dictionary<UtilityType, decimal> { [UtilityType.Water] = total }, [], [], subtotals, share);

    [Fact]
    public void Each_water_services_lines_must_add_up_to_its_subtotal()
    {
        var (problems, _) = StatementChecks.Check(WaterStatement(30m,
            new() { [ChargeService.TapWater] = 20m, [ChargeService.WasteWater] = 10m }, null,
            Water(ChargeService.TapWater, ChargeKind.StandingCharge, 15m), Water(ChargeService.WasteWater, ChargeKind.StandingCharge, 15m)));

        Assert.Equal(
        [
            "Tap water's lines add up to £15.00, but its subtotal is £20.00: a line wasn't read, or was misread.",
            "Waste water's lines add up to £15.00, but its subtotal is £10.00: a line wasn't read, or was misread."
        ], problems);
    }

    [Fact]
    public void Waste_waters_usage_not_the_stated_share_of_tap_waters_is_flagged_and_m3_are_named()
    {
        var (_, warnings) = StatementChecks.Check(WaterStatement(50m,
            new() { [ChargeService.TapWater] = 20m, [ChargeService.WasteWater] = 30m }, 92.5m,
            Water(ChargeService.TapWater, ChargeKind.Usage, 20m, 10m, 200m), Water(ChargeService.WasteWater, ChargeKind.Usage, 30m, 10m, 300m)));

        Assert.Equal(["Waste water's usage from 5 Mar 2030, 10 m³, isn't 92.5% of tap water's (10 m³)."], warnings);
        var (_, off) = StatementChecks.Check(WaterStatement(20.10m, new() { [ChargeService.TapWater] = 20.10m }, null,
            Water(ChargeService.TapWater, ChargeKind.Usage, 20.10m, 10m, 200m)));
        Assert.Contains("10 m³ at 200p comes to £20.00", Assert.Single(off));
    }
}
