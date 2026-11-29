using System.ComponentModel.DataAnnotations;
using GreenHedges.HomeServer.Common.Web.Data;
using GreenHedges.HomeServer.Utilities.Services.Statements;

namespace GreenHedges.HomeServer.Utilities.Models;

/// <summary>
/// An account with a supplier: the user-owned root for bills. One energy account covers gas and electricity. Made by
/// the first import of one of its statements.
/// </summary>
public class Account : AuditedEntity, IUserOwned
{
    public int Id { get; set; }

    [Required, StringLength(128)]
    public string UserId { get; set; } = string.Empty;

    /// <summary>Who it's with, which picks the parser for its statements. One account per supplier.</summary>
    public Supplier Supplier { get; set; }

    /// <summary>As the supplier prints it. Optional: statements aren't read for it.</summary>
    [StringLength(50)]
    public string? AccountNumber { get; set; }

    public List<Statement> Statements { get; set; } = [];
}

/// <summary>
/// One of an account's statements, as imported: known by its date and the period it covers. Statements are a ledger:
/// a later one can cancel and charge again what an earlier one did, and both are kept. Each fuel's total is its lines
/// added up (they're checked to match the statement's own on import).
/// </summary>
public class Statement : AuditedEntity
{
    public int Id { get; set; }

    public int AccountId { get; set; }
    public Account? Account { get; set; }

    public DateOnly StatementDate { get; set; }

    public DateOnly CoveringFrom { get; set; }

    public DateOnly CoveringTo { get; set; }

    /// <summary>The VAT it charged, all rates together (pounds; negative if refunded).</summary>
    public decimal Vat { get; set; }

    /// <summary>Water: the percentage of the water used that waste water is charged on, as the statement says.</summary>
    public decimal? ReturnToSewer { get; set; }

    /// <summary>The PDF's name when it was uploaded.</summary>
    [Required, StringLength(255)]
    public string FileName { get; set; } = string.Empty;

    /// <summary>
    /// The PDF itself, so it can be read again (what step 8 takes the tariffs, VAT rates and calorific values from).
    /// Never load it with a list: project it away.
    /// </summary>
    public byte[] Pdf { get; set; } = [];

    public List<StatementLine> Lines { get; set; } = [];

    /// <summary>Each fuel's tariff, as its header gives it.</summary>
    public List<StatementTariffEntry> Tariffs { get; set; } = [];

    /// <summary>The VAT it charged at each rate.</summary>
    public List<StatementVatRate> VatRates { get; set; } = [];

    /// <summary>Where a fuel's VAT rate changed partway through.</summary>
    public List<StatementVatChange> VatChanges { get; set; } = [];
}

/// <summary>A fuel's tariff on a statement's header (<see cref="StatementTariff"/>). Deleted with the statement.</summary>
public class StatementTariffEntry : AuditedEntity
{
    public int Id { get; set; }

    public int StatementId { get; set; }
    public Statement? Statement { get; set; }

    public UtilityType Utility { get; set; }

    [Required, StringLength(100)]
    public string Name { get; set; } = string.Empty;

    public DateOnly? Ends { get; set; }

    /// <summary>Pounds.</summary>
    public decimal? ExitFee { get; set; }
}

/// <summary>The VAT a statement charged at one rate (<see cref="StatementVat"/>). Deleted with the statement.</summary>
public class StatementVatRate : AuditedEntity
{
    public int Id { get; set; }

    public int StatementId { get; set; }
    public Statement? Statement { get; set; }

    /// <summary>A percentage: 5 for 5%.</summary>
    public decimal Rate { get; set; }

    /// <summary>Pounds: charged positive, refunded negative.</summary>
    public decimal Amount { get; set; }
}

/// <summary>A fuel's VAT rate changing partway through a statement (<see cref="VatChange"/>). Deleted with the statement.</summary>
public class StatementVatChange : AuditedEntity
{
    public int Id { get; set; }

    public int StatementId { get; set; }
    public Statement? Statement { get; set; }

    public UtilityType Utility { get; set; }

    public DateOnly On { get; set; }

    /// <summary>The new rate, a percentage.</summary>
    public decimal Rate { get; set; }
}

/// <summary>A line of a statement with an amount, as read (<see cref="StatementCharge"/>).</summary>
public class StatementLine : AuditedEntity
{
    public int Id { get; set; }

    public int StatementId { get; set; }
    public Statement? Statement { get; set; }

    /// <summary>Its place on the statement, from 1.</summary>
    public int Position { get; set; }

    /// <summary>Null for a payment or refund: they're the account's.</summary>
    public UtilityType? Utility { get; set; }

    public ChargeKind Kind { get; set; }

    [Required, StringLength(200)]
    public string Description { get; set; } = string.Empty;

    /// <summary>The first date it covers.</summary>
    public DateOnly From { get; set; }

    /// <summary>The last: for energy, the date of the read it runs to (not itself used); for a standing charge, the last day charged.</summary>
    public DateOnly To { get; set; }

    /// <summary>Pounds: a charge positive, a credit negative.</summary>
    public decimal Amount { get; set; }

    public decimal? Units { get; set; }

    /// <summary>Pence per kWh.</summary>
    public decimal? UnitRate { get; set; }

    public int? Days { get; set; }

    /// <summary>Pence per day.</summary>
    public decimal? StandingCharge { get; set; }

    /// <summary>Gas: the m³ its kWh were worked out from.</summary>
    public decimal? GasUnits { get; set; }

    /// <summary>Gas: as printed, rounded to one place. The value used is worked out from the kWh (<see cref="StatementCharge.CalorificValue"/>).</summary>
    public decimal? PrintedCalorificValue { get; set; }

    public decimal? StartRead { get; set; }
    public DateOnly? StartReadOn { get; set; }
    public ReadKind? StartReadKind { get; set; }

    public decimal? EndRead { get; set; }
    public DateOnly? EndReadOn { get; set; }
    public ReadKind? EndReadKind { get; set; }

    /// <summary>Water: tap water or waste water; null for energy.</summary>
    public ChargeService? Service { get; set; }
}

/// <summary>
/// A statement PDF uploaded and waiting to be imported: the preview and the import both read it, so the import is
/// exactly what was previewed. Deleted by the import, and any left over by the next upload.
/// </summary>
public class StatementUpload : AuditedEntity, IUserOwned
{
    public int Id { get; set; }

    [Required, StringLength(128)]
    public string UserId { get; set; } = string.Empty;

    [Required, StringLength(255)]
    public string FileName { get; set; } = string.Empty;

    public byte[] Pdf { get; set; } = [];
}

/// <summary>What a rate is for.</summary>
public enum RateKind
{
    /// <summary>Pence per kWh.</summary>
    UnitRate,

    /// <summary>Pence per day.</summary>
    StandingCharge,

    /// <summary>A percentage.</summary>
    Vat
}

/// <summary>
/// A rate entered by hand, for days no statement covers yet (a new tariff's first month): it applies from its date
/// until the next one of its kind. Where a statement covers a day, the statement's rate is used.
/// </summary>
public class EnteredRate : AuditedEntity
{
    public int Id { get; set; }

    public int AccountId { get; set; }
    public Account? Account { get; set; }

    public UtilityType Utility { get; set; }

    public RateKind Kind { get; set; }

    public DateOnly From { get; set; }

    /// <summary>
    /// Pence per unit (kWh or m³), pence per day, or a percentage, by <see cref="Kind"/>; a water standing charge in
    /// pounds a year (as the supplier publishes it), used as each half-year's daily share.
    /// </summary>
    public decimal Value { get; set; }

    /// <summary>Water: tap water or waste water; null for energy.</summary>
    public ChargeService? Service { get; set; }
}

/// <summary>A tariff entered by hand, as a statement's header would give it, with the start it doesn't print.</summary>
public class EnteredTariff : AuditedEntity
{
    public int Id { get; set; }

    public int AccountId { get; set; }
    public Account? Account { get; set; }

    public UtilityType Utility { get; set; }

    [Required, StringLength(100)]
    public string Name { get; set; } = string.Empty;

    public DateOnly StartsOn { get; set; }

    public DateOnly? EndsOn { get; set; }

    /// <summary>Pounds.</summary>
    public decimal? ExitFee { get; set; }
}
