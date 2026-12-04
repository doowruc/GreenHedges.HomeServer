using System.ComponentModel.DataAnnotations;
using GreenHedges.HomeServer.Common.Web.Data;

namespace GreenHedges.HomeServer.VehicleManager.Models;

/// <summary>
/// One line of an <see cref="Expense"/>, in the invoice's order (<see cref="Sequence"/>). <see cref="Net"/> is the line's
/// total before VAT (not a unit price) and <see cref="Vat"/> its VAT, both as printed: VAT is rounded line by line, and
/// some lines (an MOT) have none.
/// </summary>
public class ExpenseLine : AuditedEntity
{
    public const int MaxDescriptionLength = 200;
    public const int MaxPartNumberLength = 50;

    public int Id { get; set; }

    public int ExpenseId { get; set; }
    public Expense? Expense { get; set; }

    public int Sequence { get; set; }

    public ExpenseLineKind Kind { get; set; } = ExpenseLineKind.Labour;
    public ExpenseCategory Category { get; set; } = ExpenseCategory.Repair;

    [Required, StringLength(MaxDescriptionLength)]
    public string Description { get; set; } = string.Empty;

    [StringLength(MaxPartNumberLength)]
    public string? PartNumber { get; set; }

    public decimal Quantity { get; set; } = 1;
    public decimal Net { get; set; }
    public decimal Vat { get; set; }

    /// <summary>
    /// How many months a <see cref="ExpenseCategory.Tax"/> payment covers: 12, 6 or 1 (a monthly direct debit). Null
    /// for other lines (an MOT or breakdown cover is a year). Cost of ownership spreads the line over that time.
    /// </summary>
    public int? CoversMonths { get; set; }

    /// <summary>The choices for <see cref="CoversMonths"/>, longest first.</summary>
    public static readonly int[] CoversMonthsChoices = [12, 6, 1];
}
