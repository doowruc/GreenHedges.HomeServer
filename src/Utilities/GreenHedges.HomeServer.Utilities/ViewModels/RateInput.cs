using System.ComponentModel.DataAnnotations;
using GreenHedges.HomeServer.Utilities.Models;
using GreenHedges.HomeServer.Utilities.Services.Statements;

namespace GreenHedges.HomeServer.Utilities.ViewModels;

/// <summary>A rate entered by hand: its value's range depends on its kind (<see cref="Pages.Tariffs.RateRules"/>).</summary>
public class RateInput
{
    public UtilityType Utility { get; set; }

    public RateKind Kind { get; set; }

    /// <summary>Water: tap water or waste water; null for energy.</summary>
    public ChargeService? Service { get; set; }

    [Required(ErrorMessage = "Enter the date it applies from.")]
    [Display(Name = "From")]
    public DateOnly? From { get; set; }

    [Required(ErrorMessage = "Enter the rate.")]
    [Display(Name = "Rate")]
    public decimal? Value { get; set; }

    /// <summary>The row's version when the form was loaded, to detect conflicting edits. Never copied to the entity.</summary>
    public byte[] RowVersion { get; set; } = [];
}

/// <summary>A tariff entered by hand.</summary>
public class TariffInput
{
    public UtilityType Utility { get; set; }

    [Required(ErrorMessage = "Enter the tariff's name."), StringLength(100, ErrorMessage = "The name can be at most 100 characters.")]
    [Display(Name = "Name")]
    public string? Name { get; set; }

    [Required(ErrorMessage = "Enter the date it starts.")]
    [Display(Name = "Starts")]
    public DateOnly? StartsOn { get; set; }

    [Display(Name = "Ends")]
    public DateOnly? EndsOn { get; set; }

    [Range(0, 10_000, ErrorMessage = "The exit fee must be between £0 and £10,000.")]
    [Display(Name = "Exit fee")]
    public decimal? ExitFee { get; set; }

    public byte[] RowVersion { get; set; } = [];
}
