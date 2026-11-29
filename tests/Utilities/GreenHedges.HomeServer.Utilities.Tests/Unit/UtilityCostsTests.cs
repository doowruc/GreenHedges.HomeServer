using GreenHedges.HomeServer.Utilities.Models;
using GreenHedges.HomeServer.Utilities.Services;
using GreenHedges.HomeServer.Utilities.Services.Bills;
using GreenHedges.HomeServer.Utilities.Services.Statements;

namespace GreenHedges.HomeServer.Utilities.Tests.Unit;

/// <summary>Working out a utility's billed and calculated costs by month (made-up statements and readings).</summary>
public class UtilityCostsTests
{
    private const UtilityType E = UtilityType.Electricity, G = UtilityType.Gas;

    private static DateOnly D(int month, int day) => new(2030, month, day);

    /// <summary>After the made-up dates: rates carry on to here.</summary>
    private static readonly DateOnly Today = new(2031, 1, 1);

    private static StatementContents Statement(DateOnly date, params StatementCharge[] charges) =>
        new(Supplier.BritishGas, date, charges.Min(c => c.From), charges.Max(c => c.To), [], charges, new Dictionary<UtilityType, decimal>(),
            [new StatementVat(0m, 0m)], []);

    /// <summary>Energy, read to read, of <paramref name="kwh"/> at <paramref name="rate"/>p.</summary>
    private static StatementCharge Energy(UtilityType utility, DateOnly from, DateOnly to, decimal kwh, decimal rate, decimal? gasUnits = null) =>
        new(utility, ChargeKind.Usage, "Energy", from, to, kwh * rate / 100, Units: kwh, UnitRate: rate, GasUnits: gasUnits, PrintedCalorificValue: gasUnits is null ? null : 39m);

    private static StatementCharge Standing(UtilityType utility, DateOnly from, DateOnly to, decimal perDay) =>
        new(utility, ChargeKind.StandingCharge, "Standing charge", from, to, (to.DayNumber - from.DayNumber + 1) * perDay / 100,
            Days: to.DayNumber - from.DayNumber + 1, StandingCharge: perDay);

    private static StatementCharge Credit(DateOnly on, decimal amount) => new(E, ChargeKind.Credit, "Peak Save Sunday Credit", on, on, -amount);

    /// <summary>A reading with the units used since the one before, <paramref name="days"/> earlier.</summary>
    private static ReadingRow Reading(DateOnly date, decimal units, int days) => new(0, 1, date, 0m, units, days, units / days, false);

    private static UtilityCostsResult Work(UtilityType utility, ReadingRow[] readings, StatementContents[] statements,
        EnteredRateInfo[]? entered = null)
    {
        var rates = TariffHistory.Work(statements, Today, entered).Single(r => r.Utility == utility);
        return UtilityCosts.Work(utility, readings, statements, rates);
    }

    /// <summary>
    /// April: 300 kWh at 20p (£60) and 30 days at 50p (£15), read 1 April to 1 May; standing charge 2 April to 1 May.
    /// </summary>
    private static StatementContents April(params StatementCharge[] more) =>
        Statement(D(5, 2), [Energy(E, D(4, 1), D(5, 1), 300m, 20m), Standing(E, D(4, 1), D(4, 30), 50m), .. more]);

    [Fact]
    public void Billed_is_each_lines_amount_spread_over_its_days_and_matches_what_the_readings_and_rates_calculate()
    {
        var result = Work(E, [Reading(D(5, 1), 300m, 30)], [April()]);

        var april = result.Months.Single();
        Assert.Equal((2030, 4, 30, 30, 30, 30), (april.Year, april.Month, april.DaysInMonth, april.BilledDays, april.CalculatedDays, april.LikeDays));
        Assert.Equal((75m, 0m, 75m, 0m, 300m), (april.Billed, april.Credits, april.Calculated, april.Difference, april.Units));
        Assert.True(april.Whole);
    }

    [Fact]
    public void Credits_are_kept_apart_on_their_day_so_they_arent_a_difference()
    {
        var april = Work(E, [Reading(D(5, 1), 300m, 30)], [April(Credit(D(4, 6), 0.40m), Credit(D(4, 13), 0.25m))]).Months.Single();

        Assert.Equal((75m, -0.65m, 0m), (april.Billed, april.Credits, april.Difference));
    }

    [Fact]
    public void Vat_is_added_at_the_fuels_rate_for_each_day()
    {
        var at5 = April() with { Vat = [new StatementVat(5m, 3.75m)] };

        var april = Work(E, [Reading(D(5, 1), 300m, 30)], [at5]).Months.Single();

        Assert.Equal((78.75m, 78.75m), (april.Billed, april.Calculated));
    }

    [Fact]
    public void A_cancellation_and_its_charge_again_net_out_on_their_days()
    {
        var estimate = Statement(D(5, 2), Energy(E, D(4, 1), D(5, 1), 250m, 20m), Standing(E, D(4, 1), D(4, 30), 50m));
        var revision = Statement(D(6, 2),
            new StatementCharge(E, ChargeKind.Cancellation, "Cancelled energy charge from previous statement(s)", D(4, 1), D(5, 1), -50m),
            Energy(E, D(4, 1), D(5, 1), 300m, 20m));

        var april = Work(E, [Reading(D(5, 1), 300m, 30)], [estimate, revision]).Months.Single();

        Assert.Equal((75m, 0m), (april.Billed!.Value, april.Difference));
    }

    [Fact]
    public void A_reading_spreads_its_units_over_the_days_since_the_one_before_read_to_read()
    {
        // 310 kWh over the 31 days up to 15 May (14 April to 14 May): 17 days in April, 14 in May, 10 kWh a day.
        var march = Statement(D(4, 1), Energy(E, D(3, 1), D(4, 1), 0m, 20m), Standing(E, D(3, 1), D(3, 31), 50m));
        var result = Work(E, [Reading(D(5, 15), 310m, 31)], [march], [new EnteredRateInfo(1, E, RateKind.UnitRate, D(4, 1), 20m),
            new EnteredRateInfo(2, E, RateKind.StandingCharge, D(4, 1), 50m)]);

        var (may, april) = (result.Months[0], result.Months[1]);
        Assert.Equal((17, 170m, 17 * (10 * 20m + 50m) / 100), (april.CalculatedDays, april.Units, april.Calculated!.Value));
        Assert.Equal((14, 140m), (may.CalculatedDays, may.Units));
    }

    [Fact]
    public void Gas_m3_become_kwh_at_the_calorific_value_for_the_day_and_after_the_statements_at_the_latest()
    {
        // 30 m³ a month at 39.2 MJ/m³: 30 × 1.02264 × 39.2 ÷ 3.6 = 334.0624 kWh; the statement worked out its kWh with that.
        var april = Statement(D(5, 2), Energy(G, D(4, 1), D(5, 1), 334.0624m, 5m, 30m), Standing(G, D(4, 1), D(4, 30), 30m));
        var entered = new[] { new EnteredRateInfo(1, G, RateKind.UnitRate, D(5, 1), 5m), new EnteredRateInfo(2, G, RateKind.StandingCharge, D(5, 1), 30m) };

        var result = Work(G, [Reading(D(5, 1), 30m, 30), Reading(D(5, 31), 30m, 30)], [april], entered);

        Assert.Equal(334.0624m, decimal.Round(result.Months.Single(m => m.Month == 4).Units, 4));
        Assert.Equal(0m, decimal.Round(result.Months.Single(m => m.Month == 4).Difference!.Value, 2));
        Assert.Equal(334.0624m, decimal.Round(result.Months.Single(m => m.Month == 5).Units, 4));   // the latest calorific value carries on
    }

    [Fact]
    public void A_day_with_no_rate_has_no_calculated_cost_and_a_month_only_compares_like_days()
    {
        // The statement bills April; the readings run on to 16 May with no rate after April.
        var result = Work(E, [Reading(D(5, 1), 300m, 30), Reading(D(5, 16), 150m, 15)], [April()]);

        Assert.Equal([4], result.Months.Select(m => m.Month));   // May has neither a bill nor a cost
        Assert.Equal((D(5, 1), D(5, 15), null, D(5, 1)), (result.Since!.From, result.Since.To, result.Since.Cost, result.Since.NeedsRateFrom));
    }

    [Fact]
    public void A_month_partly_billed_compares_only_the_days_both_cover()
    {
        // Billed for 1 to 15 April; read from 1 April to 1 May, with an entered rate for the rest of April.
        var half = Statement(D(4, 16), Energy(E, D(4, 1), D(4, 16), 150m, 20m), Standing(E, D(4, 1), D(4, 15), 50m));

        var april = Work(E, [Reading(D(5, 1), 300m, 30)], [half],
            [new EnteredRateInfo(1, E, RateKind.UnitRate, D(4, 16), 22m), new EnteredRateInfo(2, E, RateKind.StandingCharge, D(4, 16), 50m)]).Months.Single();

        Assert.Equal((15, 30, 15), (april.BilledDays, april.CalculatedDays, april.LikeDays));
        Assert.False(april.Whole);
        Assert.Equal(0m, april.Difference);
        Assert.Equal(37.5m + 15 * (10 * 22m + 50m) / 100, april.Calculated);
    }

    [Fact]
    public void Months_are_latest_first()
    {
        var may = Statement(D(6, 2), Energy(E, D(5, 1), D(6, 1), 310m, 20m), Standing(E, D(5, 1), D(5, 31), 50m));

        Assert.Equal([5, 4], Work(E, [Reading(D(5, 1), 300m, 30), Reading(D(6, 1), 310m, 31)], [April(), may]).Months.Select(m => m.Month));
    }

    [Fact]
    public void Since_the_last_statement_is_the_readings_at_the_rates_from_the_day_after_its_energy()
    {
        var entered = new[] { new EnteredRateInfo(1, E, RateKind.UnitRate, D(5, 1), 22m), new EnteredRateInfo(2, E, RateKind.StandingCharge, D(5, 1), 55m) };

        var since = Work(E, [Reading(D(5, 1), 300m, 30), Reading(D(5, 11), 100m, 10)], [April()], entered).Since!;

        Assert.Equal((D(5, 1), D(5, 10), 10, 100m), (since.From, since.To, since.Days, since.Units));
        Assert.Equal(10 * (10 * 22m + 55m) / 100, since.Cost);
        Assert.Null(since.NeedsRateFrom);
    }

    [Fact]
    public void Since_the_last_statement_needs_a_rate_for_every_day_or_says_from_when()
    {
        var entered = new[] { new EnteredRateInfo(1, E, RateKind.UnitRate, D(5, 1), 22m) };   // no standing charge

        var since = Work(E, [Reading(D(5, 1), 300m, 30), Reading(D(5, 11), 100m, 10)], [April()], entered).Since!;

        Assert.Null(since.Cost);
        Assert.Equal(D(5, 1), since.NeedsRateFrom);
    }

    [Fact]
    public void Theres_nothing_since_the_last_statement_without_a_reading_after_it_or_without_statements()
    {
        Assert.Null(Work(E, [Reading(D(5, 1), 300m, 30)], [April()]).Since);
        Assert.Null(Work(E, [Reading(D(5, 1), 300m, 30)], []).Since);
    }

    [Fact]
    public void A_water_day_costs_its_m3_at_tap_waters_rate_and_waste_waters_on_its_share_plus_both_standing_charges()
    {
        // April: 30 m³ read 1 April to 1 May at 200p (tap) and 300p on 90% (waste); standing charges 10p and 20p a day.
        StatementCharge Line(ChargeService service, ChargeKind kind, decimal amount, decimal? units = null, decimal? rate = null, int? days = null, decimal? perDay = null) =>
            new(UtilityType.Water, kind, kind.ToString(), D(4, 1), kind == ChargeKind.Usage ? D(5, 1) : D(4, 30), amount,
                Units: units, UnitRate: rate, Days: days, StandingCharge: perDay, Service: service);
        var april = new StatementContents(Supplier.SouthEastWater, D(5, 2), D(4, 1), D(5, 1), [],
            [
                Line(ChargeService.TapWater, ChargeKind.Usage, 60m, 30m, 200m), Line(ChargeService.TapWater, ChargeKind.StandingCharge, 3m, days: 30, perDay: 10m),
                Line(ChargeService.WasteWater, ChargeKind.Usage, 81m, 27m, 300m), Line(ChargeService.WasteWater, ChargeKind.StandingCharge, 6m, days: 30, perDay: 20m)
            ],
            new Dictionary<UtilityType, decimal>(), [], [], ReturnToSewer: 90m);
        var rates = TariffHistory.Work([april], Today).Where(r => r.Utility == UtilityType.Water).ToList();

        var month = UtilityCosts.Work(UtilityType.Water, [Reading(D(5, 1), 30m, 30)], [april], rates).Months.Single();

        // A day: 1 m³ × (200p + 90% × 300p) + 10p + 20p = 500p; no VAT.
        Assert.Equal((150m, 150m, 0m, 30m), (month.Billed!.Value, month.Calculated!.Value, month.Difference!.Value, month.Units));
    }

    [Fact]
    public void A_months_cost_a_week_is_whats_billed_less_credits_over_its_billed_days_or_calculated_where_nothings_billed()
    {
        var billed = new MonthCost(2030, 4, 30, 15, 30, 15, Billed: 30m, Credits: -2m, Calculated: 60m, Difference: 0m, Units: 300m);
        var calculated = new MonthCost(2030, 5, 31, 0, 14, 0, Billed: null, Credits: null, Calculated: 20m, Difference: null, Units: 100m);

        Assert.Equal((13.07m, false), (decimal.Round(billed.PerWeek!.Value, 2), billed.PerWeekCalculated));      // £28 over 15 days
        Assert.Equal((10m, true), (calculated.PerWeek!.Value, calculated.PerWeekCalculated));                    // £20 over 14 days
        Assert.Null(new MonthCost(2030, 6, 30, 0, 0, 0, null, null, null, null, 0m).PerWeek);
    }

    [Fact]
    public void The_cost_chart_needs_two_months_and_gives_them_oldest_first()
    {
        var april = new MonthCost(2030, 4, 30, 30, 30, 30, 75m, -0.65m, 75m, 0m, 300m);
        var may = new MonthCost(2030, 5, 31, 0, 14, 0, null, null, 20m, null, 100m);

        Assert.Null(CostChart.For(new UtilityCostsResult(E, [april], null)));
        using var chart = System.Text.Json.JsonDocument.Parse(CostChart.For(new UtilityCostsResult(E, [may, april], null))!);
        Assert.Equal(["Apr 30", "May 30"], chart.RootElement.GetProperty("months").EnumerateArray().Select(m => m.GetProperty("label").GetString()));
        Assert.Equal(System.Text.Json.JsonValueKind.Null, chart.RootElement.GetProperty("months")[1].GetProperty("billed").ValueKind);
    }
}
