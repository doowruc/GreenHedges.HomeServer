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

    /// <summary>
    /// The MOT test this was for (one of its vehicle's), if any. Several expenses can share one, e.g. the MOT and a
    /// separate bill for an advisory. Cleared in code before the test is removed (<c>MotTests.SyncAsync</c>): the
    /// database can't set it null itself, as both tables already cascade from the vehicle.
    /// </summary>
    public int? MotTestId { get; set; }
    public MotTest? MotTest { get; set; }

    /// <summary>
    /// The service this was for (one of its vehicle's), if any; several expenses can share one. Cleared in code before
    /// the service is deleted (the service Delete page; a restore deletes expenses first), for the same reason.
    /// </summary>
    public int? ServiceRecordId { get; set; }
    public ServiceRecord? ServiceRecord { get; set; }

    public List<ExpenseLine> Lines { get; set; } = [];
}
