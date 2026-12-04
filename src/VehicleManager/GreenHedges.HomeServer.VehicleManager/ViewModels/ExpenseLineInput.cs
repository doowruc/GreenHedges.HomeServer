using System.ComponentModel.DataAnnotations;
using GreenHedges.HomeServer.VehicleManager.Models;

namespace GreenHedges.HomeServer.VehicleManager.ViewModels;

/// <summary>One line of the expense form: <see cref="Net"/> is the line's total before VAT, as printed.</summary>
public class ExpenseLineInput
{
    public ExpenseLineKind Kind { get; set; } = ExpenseLineKind.Labour;
    public ExpenseCategory Category { get; set; } = ExpenseCategory.Repair;

    [Required, StringLength(ExpenseLine.MaxDescriptionLength)]
    public string Description { get; set; } = string.Empty;

    [StringLength(ExpenseLine.MaxPartNumberLength)]
    [Display(Name = "Part number")]
    public string? PartNumber { get; set; }

    [Required, Range(typeof(decimal), "0.01", "9999")]
    [Display(Name = "Qty")]
    public decimal? Quantity { get; set; } = 1;

    /// <summary>The line's total before VAT. Negative for a discount.</summary>
    [Required, Range(typeof(decimal), "-99999.99", "99999.99")]
    [Display(Name = "Net (£)")]
    public decimal? Net { get; set; }

    /// <summary>As printed (blank for none).</summary>
    [Range(typeof(decimal), "-99999.99", "99999.99")]
    [Display(Name = "VAT (£)")]
    public decimal? Vat { get; set; }

    /// <summary>For a Tax line: how many months it covers (12 if not given). Ignored for other lines.</summary>
    [Display(Name = "Covers")]
    public int? CoversMonths { get; set; }

    /// <summary>Copies the fields across, tidying the text. Call only once the input is valid.</summary>
    public void ApplyTo(ExpenseLine line)
    {
        line.Kind = Kind;
        line.Category = Category;
        line.Description = Services.FuelStops.NormaliseName(Description);
        line.PartNumber = string.IsNullOrWhiteSpace(PartNumber) ? null : PartNumber.Trim();
        line.Quantity = Quantity!.Value;
        line.Net = Net!.Value;
        line.Vat = Vat ?? 0;
        line.CoversMonths = Category == ExpenseCategory.Tax ? CoversMonths ?? 12 : null;
    }
}
