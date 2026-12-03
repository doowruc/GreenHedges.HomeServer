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
}
