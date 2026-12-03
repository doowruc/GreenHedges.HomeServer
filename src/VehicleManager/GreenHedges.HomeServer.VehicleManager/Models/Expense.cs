using System.ComponentModel.DataAnnotations;
using GreenHedges.HomeServer.Common.Web.Data;

namespace GreenHedges.HomeServer.VehicleManager.Models;

/// <summary>
/// Money spent on a vehicle other than fuel and insurance: one invoice or receipt, with its <see cref="Lines"/>
/// (labour, parts and fees). Its totals come from the lines, never stored. Pages use <c>ExpenseView</c> /
/// <c>ExpenseInput</c> rather than this entity.
/// </summary>
public class Expense : AuditedEntity
{
    public const int MaxSupplierLength = 100;
    public const int MaxInvoiceNumberLength = 50;
    public const int MaxNotesLength = 500;

    public int Id { get; set; }

    public int VehicleId { get; set; }
    public Vehicle? Vehicle { get; set; }

    public DateOnly Date { get; set; }

    /// <summary>Who was paid: the garage, shop or other supplier.</summary>
    [Required, StringLength(MaxSupplierLength)]
    public string Supplier { get; set; } = string.Empty;

    [StringLength(MaxInvoiceNumberLength)]
    public string? InvoiceNumber { get; set; }

    /// <summary>The odometer reading at the time, if known (invoices often leave it out).</summary>
    public int? Mileage { get; set; }

    /// <summary>The <see cref="Mileage"/> is an estimate (the form's Estimate button), not a recorded reading.</summary>
    public bool MileageEstimated { get; set; }

    [StringLength(MaxNotesLength)]
    public string? Notes { get; set; }

    public List<ExpenseLine> Lines { get; set; } = [];
}
