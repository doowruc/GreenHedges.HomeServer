using GreenHedges.HomeServer.Utilities.Models;
using GreenHedges.HomeServer.Utilities.Services.Bills;
using GreenHedges.HomeServer.Utilities.Services.Statements;
using GreenHedges.HomeServer.Utilities.Tests.Infrastructure;

namespace GreenHedges.HomeServer.Utilities.Tests.Unit;

/// <summary>Working out each utility's rates over time from its statements (made up).</summary>
public class TariffHistoryTests
{
    private static DateOnly D(int month, int day) => new(2030, month, day);

    private const UtilityType E = UtilityType.Electricity, G = UtilityType.Gas;

    private static StatementContents Statement(DateOnly date, DateOnly from, DateOnly to, StatementCharge[] charges,
        StatementVat[]? vat = null, VatChange[]? vatChanges = null, StatementTariff[]? tariffs = null) =>
        new(Supplier.BritishGas, date, from, to, tariffs ?? [], charges, new Dictionary<UtilityType, decimal>(), vat ?? [new(5m, 1m)], vatChanges ?? []);

    /// <summary>Energy, read to read: <paramref name="to"/> is the day of the read it runs to.</summary>
    private static StatementCharge Energy(UtilityType utility, DateOnly from, DateOnly to, decimal rate, decimal kwh = 100m, decimal? gasUnits = null) =>
        new(utility, ChargeKind.Usage, "Energy", from, to, kwh * rate / 100, Units: kwh, UnitRate: rate, GasUnits: gasUnits, PrintedCalorificValue: gasUnits is null ? null : 39.4m);

    /// <summary>A standing charge, both ends counted.</summary>
    private static StatementCharge Standing(UtilityType utility, DateOnly from, DateOnly to, decimal perDay) =>
        new(utility, ChargeKind.StandingCharge, "Standing charge", from, to, 1m, Days: to.DayNumber - from.DayNumber + 1, StandingCharge: perDay);

    /// <summary>Before the statements: nothing after them to fill.</summary>
    private static readonly DateOnly EarlyToday = new(2030, 1, 1);

    private static UtilityRates For(UtilityType utility, params StatementContents[] statements) =>
        TariffHistory.Work(statements, EarlyToday).Single(r => r.Utility == utility);

    private static UtilityRates With(UtilityType utility, DateOnly today, EnteredRateInfo[] entered, params StatementContents[] statements) =>
        TariffHistory.Work(statements, today, entered).Single(r => r.Utility == utility);

    private static EnteredRateInfo Entered(int id, RateKind kind, DateOnly from, decimal value, UtilityType utility = E) => new(id, utility, kind, from, value);

    private static StatementContents March(decimal unitRate = 20m, decimal standing = 50m) => Statement(D(4, 2), D(3, 1), D(4, 1),
        [Energy(E, D(3, 1), D(4, 1), unitRate), Standing(E, D(3, 2), D(4, 1), standing)]);

    private static StatementContents April(decimal unitRate = 20m, decimal standing = 50m) => Statement(D(5, 2), D(4, 1), D(5, 1),
        [Energy(E, D(4, 1), D(5, 1), unitRate), Standing(E, D(4, 2), D(5, 1), standing)]);

    [Fact]
    public void A_unit_rate_runs_read_to_read_and_a_standing_charge_counts_both_ends()
    {
        var rates = For(E, March());

        Assert.Equal([new RatePeriod(D(3, 1), D(3, 31), 20m, D(4, 2), D(4, 2))], rates.UnitRates);
        Assert.Equal([new RatePeriod(D(3, 2), D(4, 1), 50m, D(4, 2), D(4, 2))], rates.StandingCharges);
        Assert.Equal((D(3, 1), D(4, 1)), (rates.CoveredFrom, rates.CoveredTo));
    }

    [Fact]
    public void The_same_rate_on_consecutive_statements_is_one_period_and_a_new_rate_starts_another()
    {
        var same = For(E, March(), April());
        Assert.Equal([new RatePeriod(D(3, 1), D(4, 30), 20m, D(4, 2), D(5, 2))], same.UnitRates);

        var changed = For(E, March(), April(unitRate: 22m, standing: 55m));
        Assert.Equal([(D(3, 1), D(3, 31), 20m), (D(4, 1), D(4, 30), 22m)], changed.UnitRates.Select(p => (p.From, p.To!.Value, p.Value)));
        Assert.Equal([(D(3, 2), D(4, 1), 50m), (D(4, 2), D(5, 1), 55m)], changed.StandingCharges.Select(p => (p.From, p.To!.Value, p.Value)));
    }

    [Fact]
    public void Cancellations_are_left_out_as_they_repeat_earlier_charges()
    {
        var cancelled = new StatementCharge(E, ChargeKind.Cancellation, "Cancelled standing charge", D(3, 2), D(4, 1), -1m, Days: 31, StandingCharge: 99m);

        var rates = For(E, Statement(D(4, 2), D(3, 1), D(4, 1), [cancelled, Standing(E, D(3, 2), D(4, 1), 50m)]));

        Assert.Equal([50m], rates.StandingCharges.Select(p => p.Value));
    }

    [Fact]
    public void Where_statements_overlap_the_later_wins_and_a_different_rate_is_a_conflict()
    {
        var reissued = Statement(D(4, 20), D(3, 1), D(4, 1), [Energy(E, D(3, 1), D(4, 1), 21m), Standing(E, D(3, 2), D(4, 1), 50m)]);

        var rates = For(E, reissued, March());   // in any order: by statement date

        Assert.Equal([21m], rates.UnitRates.Select(p => p.Value));
        Assert.Equal([new RateConflict("Unit rate", D(3, 1), D(3, 31), 20m, 21m, D(4, 2), D(4, 20))], rates.Conflicts);
    }

    [Fact]
    public void Gas_has_the_calorific_value_its_kwh_were_worked_out_with_and_a_revised_one_isnt_a_conflict()
    {
        // 37.1 m³ for 415.2 kWh is 39.397; a re-issued statement with an actual read gives 40 m³ for 448 kWh, 39.427.
        var estimated = Statement(D(4, 2), D(3, 1), D(4, 1), [Energy(G, D(3, 1), D(4, 1), 5m, 415.2m, 37.1m)]);
        var revised = Statement(D(5, 2), D(3, 1), D(4, 1), [Energy(G, D(3, 1), D(4, 1), 5m, 448m, 40m)]);

        var rates = For(G, estimated, revised);

        Assert.Equal([(D(3, 1), D(3, 31), 39.427m)], rates.CalorificValues.Select(p => (p.From, p.To!.Value, p.Value)));
        Assert.Empty(rates.Conflicts);
        Assert.Equal(39.397m, For(G, estimated).CalorificValues.Single().Value);
    }

    [Fact]
    public void Missing_days_between_statements_are_gaps_each_kind_on_its_own()
    {
        var may = Statement(D(6, 2), D(5, 1), D(6, 1), [Energy(E, D(5, 1), D(6, 1), 20m), Standing(E, D(5, 2), D(6, 1), 50m)]);

        var rates = For(E, March(), may);   // April's statement not imported

        Assert.Equal([new RateGap("Unit rate", D(4, 1), D(4, 30), false), new RateGap("Standing charge", D(4, 2), D(5, 1), false)], rates.Gaps);
        Assert.Empty(For(E, March(), April(), may).Gaps);   // energy to the day before a read, standing charges including it: no gap
    }

    [Fact]
    public void A_statement_with_one_vat_rate_sets_it_from_its_start_for_the_fuels_it_charges()
    {
        var statements = new[] { March(), April() with { Vat = [new(20m, 1m)] } };

        Assert.Equal([new RatePeriod(D(3, 1), D(3, 31), 5m, D(4, 2), D(4, 2)), new RatePeriod(D(4, 1), null, 20m, D(5, 2), D(5, 2))],
            For(E, statements).Vat);
        Assert.Empty(For(G, statements).Vat);   // they only charge electricity

        var dual = March() with { Charges = [.. March().Charges, Energy(G, D(3, 1), D(4, 1), 5m)] };
        Assert.Equal(For(E, dual).Vat, For(G, dual).Vat);
    }

    [Fact]
    public void A_vat_change_sets_one_fuels_rate_and_a_statement_with_several_rates_and_no_change_keeps_it()
    {
        var change = March() with { Vat = [new(0m, 0m), new(5m, 1m)], VatChanges = [new VatChange(E, D(3, 20), 0m)] };
        var after = April() with { Vat = [new(0m, 0m), new(5m, 1m)] };   // electricity at 0%, gas at 5%: which isn't said

        // February's charges both fuels at 5%.
        var february = Statement(D(3, 1), D(2, 1), D(3, 1), [Energy(E, D(2, 1), D(3, 1), 20m), Energy(G, D(2, 1), D(3, 1), 5m)]);

        Assert.Equal([(D(3, 20), (DateOnly?)null, 0m)], For(E, february, change, after).Vat
            .Skip(1).Select(p => (p.From, p.To, p.Value)));
        Assert.Equal([(D(2, 1), D(3, 19), 5m)], For(E, february, change, after).Vat
            .Take(1).Select(p => (p.From, p.To!.Value, p.Value)));
        Assert.Equal([(D(2, 1), (DateOnly?)null, 5m)], For(G, february, change, after).Vat
            .Select(p => (p.From, p.To, p.Value)));
    }

    [Fact]
    public void Tariffs_are_named_with_the_statement_periods_that_name_them()
    {
        StatementTariff Fixed(decimal fee) => new(E, "Example Fixed", D(12, 31), fee);
        var statements = new[]
        {
            March() with { Tariffs = [Fixed(50m), new StatementTariff(G, "Example Gas", null, null)] },
            April() with { Tariffs = [Fixed(60m)] },
            Statement(D(6, 2), D(5, 1), D(6, 1), [], tariffs: [new StatementTariff(E, "Example Variable", null, null)])
        };

        Assert.Equal(
        [
            new TariffSeen("Example Fixed", D(12, 31), 60m, D(3, 1), D(5, 1), 2),
            new TariffSeen("Example Variable", null, null, D(5, 1), D(6, 1), 1)
        ], For(E, statements).Tariffs);
    }

    [Fact]
    public void A_utility_with_no_statement_lines_has_nothing()
    {
        var gas = For(G, March());

        Assert.Empty(gas.UnitRates);
        Assert.Empty(gas.Gaps);
        Assert.Null(gas.CoveredFrom);
    }

    [Fact]
    public void Days_after_the_statements_up_to_today_with_no_rate_are_a_gap_to_enter_one_for()
    {
        var rates = With(E, D(4, 10), [], March());

        Assert.Equal([new RateGap("Unit rate", D(4, 1), D(4, 10), true), new RateGap("Standing charge", D(4, 2), D(4, 10), true)], rates.Gaps);
    }

    [Fact]
    public void An_entered_rate_fills_the_days_after_the_statements_and_carries_on()
    {
        var rates = With(E, D(4, 10), [Entered(1, RateKind.UnitRate, D(4, 1), 22m), Entered(2, RateKind.StandingCharge, D(4, 1), 55m)], March());

        Assert.Equal([new RatePeriod(D(3, 1), D(3, 31), 20m, D(4, 2), D(4, 2)), new RatePeriod(D(4, 1), null, 22m, null, null, 1)], rates.UnitRates);
        Assert.Equal([new RatePeriod(D(3, 2), D(4, 1), 50m, D(4, 2), D(4, 2)), new RatePeriod(D(4, 2), null, 55m, null, null, 2)], rates.StandingCharges);
        Assert.Empty(rates.Gaps);
        // Up to today: 1 to 10 April, and the standing charge's 2 to 10 April (the 1st is the statement's).
        Assert.Equal([(1, 10), (2, 9)], rates.EnteredRates.Select(u => (u.Rate.Id, u.DaysUsed)));
    }

    [Fact]
    public void Where_a_statement_covers_an_entered_rates_days_the_statements_rate_is_used_and_a_difference_shown()
    {
        var rates = With(E, D(3, 20), [Entered(1, RateKind.UnitRate, D(3, 15), 21m)], March());

        Assert.Equal([20m], rates.UnitRates.Select(p => p.Value));
        var use = rates.EnteredRates.Single();
        Assert.Equal(0, use.DaysUsed);
        Assert.Equal([new RateDifference(D(3, 15), D(3, 31), 21m, 20m)], use.Differences);
    }

    [Fact]
    public void The_same_entered_rate_as_a_statements_is_no_difference()
    {
        var use = With(E, D(3, 20), [Entered(1, RateKind.UnitRate, D(3, 15), 20m)], March()).EnteredRates.Single();

        Assert.Empty(use.Differences);
    }

    [Fact]
    public void An_entered_rate_applies_until_the_next_of_its_kind_and_can_fill_a_missing_statements_days()
    {
        var may = Statement(D(6, 2), D(5, 1), D(6, 1), [Energy(E, D(5, 1), D(6, 1), 20m)]);

        var rates = With(E, D(4, 1), [Entered(1, RateKind.UnitRate, D(4, 1), 21m), Entered(2, RateKind.UnitRate, D(4, 20), 23m)], March(), may);

        Assert.Equal([(D(3, 1), (DateOnly?)D(3, 31), 20m, false), (D(4, 1), D(4, 19), 21m, true), (D(4, 20), D(4, 30), 23m, true), (D(5, 1), D(5, 31), 20m, false)],
            rates.UnitRates.Select(p => (p.From, p.To, p.Value, p.Entered)));
        Assert.DoesNotContain(rates.Gaps, g => g.What == "Unit rate");
    }

    [Fact]
    public void Vat_carries_on_past_the_statements_unless_an_entered_rate_is_later_than_their_last_setting()
    {
        // The statements set 5% from 1 March.
        Assert.Equal([new RatePeriod(D(3, 1), null, 5m, D(4, 2), D(4, 2))], With(E, D(4, 20), [], March()).Vat);

        var entered = With(E, D(4, 20), [Entered(1, RateKind.Vat, D(4, 10), 0m)], March()).Vat;
        Assert.Equal([(D(3, 1), (DateOnly?)D(4, 9), 5m, false), (D(4, 10), null, 0m, true)], entered.Select(p => (p.From, p.To, p.Value, p.Entered)));

        // Entered before the statements' 5%: the statements' is newer, so it carries on.
        var older = With(E, D(4, 20), [Entered(1, RateKind.Vat, D(2, 1), 0m)], March()).Vat;
        Assert.Equal([(D(2, 1), (DateOnly?)D(2, 28), 0m, true), (D(3, 1), null, 5m, false)], older.Select(p => (p.From, p.To, p.Value, p.Entered)));
    }

    [Fact]
    public void Entered_tariffs_are_each_utilitys_own_in_date_order()
    {
        var tariffs = TariffHistory.Work([March()], EarlyToday, [],
        [
            new EnteredTariffInfo(2, E, "Later", D(6, 1), null, null),
            new EnteredTariffInfo(1, E, "Earlier", D(4, 1), D(5, 31), 50m),
            new EnteredTariffInfo(3, G, "Gas", D(4, 1), null, null)
        ]).Single(r => r.Utility == E).EnteredTariffs;

        Assert.Equal(["Earlier", "Later"], tariffs.Select(t => t.Name));
    }

    [Fact]
    public void An_entered_rate_dated_after_today_is_in_force_from_its_date()
    {
        var rates = With(E, D(3, 20), [Entered(1, RateKind.UnitRate, D(5, 1), 22m)], March());

        Assert.Equal(new RatePeriod(D(5, 1), null, 22m, null, null, 1), rates.UnitRates[^1]);
    }

    // Water: the made-up statement (TestWaterStatement), read: usage 2 November 2030 to 2 May 2031 split at 31 March,
    // standing charges for 1 April to 30 September 2031, waste water 92.5%.
    private static StatementContents WaterStatement() => new SouthEastWaterStatementParser().Parse(TestWaterStatement.AprilSpanning()).Statement!;

    private static UtilityRates Water(ChargeService service, DateOnly today, EnteredRateInfo[]? entered = null, params StatementContents[] statements) =>
        TariffHistory.Work(statements, today, entered).Single(r => r.Utility == UtilityType.Water && r.Service == service);

    private static DateOnly Y(int year, int month, int day) => new(year, month, day);

    [Fact]
    public void Water_has_a_set_of_rates_for_each_service_and_energy_one()
    {
        var rates = TariffHistory.Work([WaterStatement()], EarlyToday);

        Assert.Equal([(UtilityType.Electricity, (ChargeService?)null), (UtilityType.Gas, null), (UtilityType.Water, ChargeService.TapWater), (UtilityType.Water, ChargeService.WasteWater)],
            rates.Select(r => (r.Utility, r.Service)));
        Assert.Equal(["Water: tap water", "Water: waste water"], rates.Skip(2).Select(r => r.Title));
    }

    [Fact]
    public void Waters_rates_carry_on_to_the_end_of_the_charging_year_after_its_last_statement()
    {
        var tap = Water(ChargeService.TapWater, EarlyToday, null, WaterStatement());

        Assert.Equal(
        [
            (Y(2030, 11, 2), (DateOnly?)Y(2031, 3, 31), 229.48m, false),
            (Y(2031, 4, 1), Y(2031, 5, 1), 265m, false),
            (Y(2031, 5, 2), Y(2032, 3, 31), 265m, true)
        ], tap.UnitRates.Select(p => (p.From, p.To, p.Value, p.Carried)));
        // The standing charge, billed to 30 September, carries on for the other half: the same six months' amount over its days.
        Assert.Equal([(Y(2031, 4, 1), (DateOnly?)Y(2031, 9, 30), 16.393m, false), (Y(2031, 10, 1), Y(2032, 3, 31), 16.393m, true)],
            tap.StandingCharges.Select(p => (p.From, p.To, p.Value, p.Carried)));
    }

    [Fact]
    public void A_carried_standing_charge_is_the_same_six_months_amount_over_the_next_halfs_days()
    {
        // £30.00 for 1 April to 30 September 2030 (183 days); 1 October 2030 to 31 March 2031 has 182.
        var water = new StatementContents(Supplier.SouthEastWater, Y(2030, 5, 10), Y(2030, 4, 1), Y(2030, 5, 1), [],
            [new StatementCharge(UtilityType.Water, ChargeKind.StandingCharge, "Standing charge", Y(2030, 4, 1), Y(2030, 9, 30), 30m,
                Days: 183, StandingCharge: 16.393m, Service: ChargeService.TapWater)],
            new Dictionary<UtilityType, decimal>(), [], []);

        Assert.Equal(16.484m, Water(ChargeService.TapWater, EarlyToday, null, water).StandingCharges[^1].Value);
    }

    [Fact]
    public void An_entered_water_rate_wins_over_a_carried_one()
    {
        var tap = Water(ChargeService.TapWater, EarlyToday, [new EnteredRateInfo(1, UtilityType.Water, RateKind.UnitRate, Y(2032, 1, 1), 270m, ChargeService.TapWater)],
            WaterStatement());

        Assert.Equal([(Y(2031, 5, 2), (DateOnly?)Y(2031, 12, 31), 265m, true, false), (Y(2032, 1, 1), null, 270m, false, true)],
            tap.UnitRates.Skip(2).Select(p => (p.From, p.To, p.Value, p.Carried, p.Entered)));
    }

    [Fact]
    public void An_entered_water_standing_charge_is_a_years_amount_used_as_each_halfs_daily_share()
    {
        var rate = new EnteredRateInfo(1, UtilityType.Water, RateKind.StandingCharge, Y(2030, 1, 1), 60m, ChargeService.TapWater);

        Assert.Equal(16.393m, TariffHistory.HalfYearShare(rate, Y(2031, 6, 1)));    // £30 over 183 days
        Assert.Equal(16.484m, TariffHistory.HalfYearShare(rate, Y(2031, 1, 1)));    // £30 over 182 (October 2030 to March 2031)
        Assert.Equal(16.393m, TariffHistory.HalfYearShare(rate, Y(2032, 1, 1)));    // a leap year's: 183
        // The same as the statement's for its half, so no difference.
        Assert.Empty(Water(ChargeService.TapWater, EarlyToday, [rate with { From = Y(2031, 4, 1) }], WaterStatement()).EnteredRates.Single().Differences);
    }

    [Fact]
    public void Water_has_no_vat_and_its_statements_dont_set_energys_or_energys_waters()
    {
        var both = new[] { WaterStatement(), March() };

        Assert.Equal([(Y(2030, 11, 2), (DateOnly?)null, 0m)], Water(ChargeService.TapWater, EarlyToday, null, both).Vat.Select(p => (p.From, p.To, p.Value)));
        Assert.Equal([5m], For(E, both).Vat.Select(p => p.Value));
    }

    [Fact]
    public void Waste_water_carries_the_share_of_the_water_used_its_charged_on()
    {
        var rates = TariffHistory.Work([WaterStatement()], EarlyToday);

        Assert.Equal([(Y(2030, 11, 2), (DateOnly?)Y(2031, 5, 1), 92.5m)],
            rates.Single(r => r.Service == ChargeService.WasteWater).ReturnToSewer!.Select(p => (p.From, p.To, p.Value)));
        Assert.Null(rates.Single(r => r.Service == ChargeService.TapWater).ReturnToSewer);
    }
}
