using GreenHedges.HomeServer.Utilities.Models;

namespace GreenHedges.HomeServer.Utilities.Services.Statements;

/// <summary>Who sent a statement, which picks the parser that reads it.</summary>
public enum Supplier
{
    BritishGas,
    SouthEastWater
}

/// <summary>What part of a utility a line is for: water has two, each with its own rates; energy has none.</summary>
public enum ChargeService
{
    /// <summary>The water supply.</summary>
    TapWater,

    /// <summary>Waste water to the sewer ("down the drain"), charged on a share of the water used.</summary>
    WasteWater
}

/// <summary>What a statement line is.</summary>
public enum ChargeKind
{
    /// <summary>Units used at a unit rate: kWh of energy or m³ of water (including a revised charge after a meter read).</summary>
    Usage,

    /// <summary>Days at a daily standing charge (water's: a lump for six months, its daily share worked out).</summary>
    StandingCharge,

    /// <summary>Taking off what an earlier statement charged, as it's been charged again (a credit).</summary>
    Cancellation,

    /// <summary>An adjustment before VAT, such as a reward for using less at peak times (a credit).</summary>
    Credit,

    /// <summary>
    /// Money into or out of the account, not for any one utility: a payment received (a credit) or a refund paid out
    /// (a charge). Every line under "Payments".
    /// </summary>
    Payment,

    /// <summary>A line with an amount that isn't any of the above: counted, and flagged.</summary>
    Other
}

/// <summary>How a meter read on a statement was taken.</summary>
public enum ReadKind
{
    Actual,
    /// <summary>The supplier's estimate (water's "calculated" reads too).</summary>
    Estimated,
    /// <summary>The first read when the account or tariff started.</summary>
    Initial
}

public sealed record MeterRead(decimal Value, DateOnly Date, ReadKind Kind);

/// <summary>A line of a statement with an amount.</summary>
/// <param name="Utility">The section it's in; null for a payment.</param>
/// <param name="Description">The line's own words, without its dates and amount, as printed.</param>
/// <param name="From">The first date it covers.</param>
/// <param name="To">The last: for usage, the date of the read it runs to (so not itself used); for a standing charge, the last day charged; the same as <paramref name="From"/> for a line with one date.</param>
/// <param name="Amount">In pounds: a charge positive, a credit (CR) negative.</param>
/// <param name="Units">Usage: the units charged, in the utility's unit (kWh, or m³ of water); a cancelled standing charge has none.</param>
/// <param name="UnitRate">Usage: pence per unit.</param>
/// <param name="Days">A standing charge (or a cancelled one): the days.</param>
/// <param name="StandingCharge">Pence per day.</param>
/// <param name="GasUnits">Gas energy: the m³ the kWh were worked out from.</param>
/// <param name="PrintedCalorificValue">Gas energy: the calorific value as printed, rounded to one place.</param>
/// <param name="StartRead">Usage: the read it runs from.</param>
/// <param name="EndRead">Usage: the read it runs to.</param>
/// <param name="Service">Water: tap water or waste water; null for energy.</param>
public sealed record StatementCharge(
    UtilityType? Utility,
    ChargeKind Kind,
    string Description,
    DateOnly From,
    DateOnly To,
    decimal Amount,
    decimal? Units = null,
    decimal? UnitRate = null,
    int? Days = null,
    decimal? StandingCharge = null,
    decimal? GasUnits = null,
    decimal? PrintedCalorificValue = null,
    MeterRead? StartRead = null,
    MeterRead? EndRead = null,
    ChargeService? Service = null)
{
    /// <summary>
    /// Gas: the calorific value the kWh were actually worked out with (the printed one is rounded), from
    /// kWh = m³ × <see cref="GasConversion.VolumeCorrection"/> × calorific value ÷ 3.6. Null without both.
    /// </summary>
    public decimal? CalorificValue => Units is { } kwh && GasUnits is > 0 and var units
        ? Math.Round(kwh * GasConversion.KwhPerMegajoule / (units * GasConversion.VolumeCorrection), 3)
        : null;
}

/// <summary>The gas conversion: kWh = m³ × volume correction × calorific value (MJ/m³) ÷ 3.6.</summary>
public static class GasConversion
{
    public const decimal VolumeCorrection = 1.02264m;
    public const decimal KwhPerMegajoule = 3.6m;
}

/// <summary>A utility's tariff, as the statement's header gives it.</summary>
public sealed record StatementTariff(UtilityType Utility, string Name, DateOnly? Ends, decimal? ExitFee);

/// <summary>VAT charged at one rate.</summary>
/// <param name="Amount">In pounds: charged positive, refunded negative.</param>
public sealed record StatementVat(decimal Rate, decimal Amount);

/// <summary>A utility's VAT rate changed partway through the statement.</summary>
public sealed record VatChange(UtilityType Utility, DateOnly On, decimal Rate);

/// <summary>A statement as read: everything with an amount, the header's tariffs, VAT and each utility's total.</summary>
/// <param name="FuelTotals">Each utility's total excluding VAT, as printed: the check its lines must add up to.</param>
/// <param name="ServiceTotals">Water: each service's subtotal, as printed: the check its lines must add up to.</param>
/// <param name="ReturnToSewer">Water: the percentage of the water used that waste water is charged on.</param>
public sealed record StatementContents(
    Supplier Supplier,
    DateOnly StatementDate,
    DateOnly CoveringFrom,
    DateOnly CoveringTo,
    IReadOnlyList<StatementTariff> Tariffs,
    IReadOnlyList<StatementCharge> Charges,
    IReadOnlyDictionary<UtilityType, decimal> FuelTotals,
    IReadOnlyList<StatementVat> Vat,
    IReadOnlyList<VatChange> VatChanges,
    IReadOnlyDictionary<ChargeService, decimal>? ServiceTotals = null,
    decimal? ReturnToSewer = null);

/// <summary>What reading a PDF came to.</summary>
/// <param name="Statement">Null when it couldn't be read at all.</param>
/// <param name="Problems">Why it can't be imported: it couldn't be read, or its lines don't add up. Empty if it can.</param>
/// <param name="Warnings">What looks odd but doesn't stop it: shown in the preview.</param>
public sealed record StatementReading(StatementContents? Statement, IReadOnlyList<string> Problems, IReadOnlyList<string> Warnings)
{
    public bool CanImport => Statement is not null && Problems.Count == 0;
}
