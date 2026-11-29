using GreenHedges.HomeServer.Utilities.Models;
using GreenHedges.HomeServer.Utilities.Services.Bills;
using GreenHedges.HomeServer.Utilities.Services.Statements;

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
        new(utility, ChargeKind.Energy, "Energy", from, to, kwh * rate / 100, Kwh: kwh, UnitRate: rate, GasUnits: gasUnits, PrintedCalorificValue: gasUnits is null ? null : 39.4m);

    /// <summary>A standing charge, both ends counted.</summary>
    private static StatementCharge Standing(UtilityType utility, DateOnly from, DateOnly to, decimal perDay) =>
        new(utility, ChargeKind.StandingCharge, "Standing charge", from, to, 1m, Days: to.DayNumber - from.DayNumber + 1, StandingCharge: perDay);

    private static UtilityRates For(UtilityType utility, params StatementContents[] statements) =>
        TariffHistory.Work(statements).Single(r => r.Utility == utility);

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

        Assert.Equal([new RateGap("Unit rate", D(4, 1), D(4, 30)), new RateGap("Standing charge", D(4, 2), D(5, 1))], rates.Gaps);
        Assert.Empty(For(E, March(), April(), may).Gaps);   // energy to the day before a read, standing charges including it: no gap
    }

    [Fact]
    public void A_statement_with_one_vat_rate_sets_it_for_both_fuels_from_its_start()
    {
        var statements = new[] { March(), April() with { Vat = [new(20m, 1m)] } };

        Assert.Equal([new RatePeriod(D(3, 1), D(3, 31), 5m, D(4, 2), D(4, 2)), new RatePeriod(D(4, 1), null, 20m, D(5, 2), D(5, 2))],
            For(E, statements).Vat);
        Assert.Equal(For(E, statements).Vat, For(G, statements).Vat);
    }

    [Fact]
    public void A_vat_change_sets_one_fuels_rate_and_a_statement_with_several_rates_and_no_change_keeps_it()
    {
        var change = March() with { Vat = [new(0m, 0m), new(5m, 1m)], VatChanges = [new VatChange(E, D(3, 20), 0m)] };
        var after = April() with { Vat = [new(0m, 0m), new(5m, 1m)] };   // electricity at 0%, gas at 5%: which isn't said

        Assert.Equal([(D(3, 20), (DateOnly?)null, 0m)], For(E, Statement(D(3, 1), D(2, 1), D(3, 1), []), change, after).Vat
            .Skip(1).Select(p => (p.From, p.To, p.Value)));
        Assert.Equal([(D(2, 1), D(3, 19), 5m)], For(E, Statement(D(3, 1), D(2, 1), D(3, 1), []), change, after).Vat
            .Take(1).Select(p => (p.From, p.To!.Value, p.Value)));
        Assert.Equal([(D(2, 1), (DateOnly?)null, 5m)], For(G, Statement(D(3, 1), D(2, 1), D(3, 1), []), change, after).Vat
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
}
