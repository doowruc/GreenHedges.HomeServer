using System.ComponentModel.DataAnnotations;
using System.Linq.Expressions;
using GreenHedges.HomeServer.VehicleManager.Models;
using GreenHedges.HomeServer.VehicleManager.Services;

namespace GreenHedges.HomeServer.VehicleManager.ViewModels;

/// <summary>The expense form: the invoice's details and its lines, in order.</summary>
public class ExpenseInput : IValidatableObject
{
    [Required]
    [DataType(DataType.Date)]
    public DateOnly? Date { get; set; }

    [Required, StringLength(Expense.MaxSupplierLength)]
    [Display(Name = "Supplier or garage")]
    public string Supplier { get; set; } = string.Empty;

    [StringLength(Expense.MaxInvoiceNumberLength)]
    [Display(Name = "Invoice number")]
    public string? InvoiceNumber { get; set; }

    [Range(0, 9_999_999)]
    public int? Mileage { get; set; }

    [Display(Name = "Mileage estimated")]
    public bool MileageEstimated { get; set; }

    [StringLength(Expense.MaxNotesLength)]
    public string? Notes { get; set; }

    /// <summary>The MOT test it was for, one of the vehicle's (checked by the page), or none.</summary>
    [Display(Name = "MOT test")]
    public int? MotTestId { get; set; }

    /// <summary>The service it was for, one of the vehicle's (checked by the page), or none.</summary>
    [Display(Name = "Service")]
    public int? ServiceRecordId { get; set; }

    public List<ExpenseLineInput> Lines { get; set; } = [];

    /// <summary>The row's version when the form was loaded, to detect conflicting edits. Never copied to the entity.</summary>
    public byte[] RowVersion { get; set; } = [];

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Lines.Count == 0) yield return new ValidationResult("Add at least one line.");
        if (MileageEstimated && Mileage is null)
            yield return new ValidationResult("An estimated mileage needs a mileage.", [nameof(Mileage)]);
        for (var i = 0; i < Lines.Count; i++)
            if (Lines[i].Category == ExpenseCategory.Tax && Lines[i].CoversMonths is { } months && !ExpenseLine.CoversMonthsChoices.Contains(months))
                yield return new ValidationResult("Choose 12, 6 or 1 months.", [$"{nameof(Lines)}[{i}].{nameof(ExpenseLineInput.CoversMonths)}"]);
    }

    /// <summary>The form for an expense, its lines in order.</summary>
    public static readonly Expression<Func<Expense, ExpenseInput>> Projection = x => new ExpenseInput
    {
        Date = x.Date, Supplier = x.Supplier, InvoiceNumber = x.InvoiceNumber, Mileage = x.Mileage,
        MileageEstimated = x.MileageEstimated, Notes = x.Notes, MotTestId = x.MotTestId, ServiceRecordId = x.ServiceRecordId, RowVersion = x.RowVersion,
        Lines = x.Lines.OrderBy(l => l.Sequence).Select(l => new ExpenseLineInput
        {
            Kind = l.Kind, Category = l.Category, Description = l.Description, PartNumber = l.PartNumber,
            Quantity = l.Quantity, Net = l.Net, Vat = l.Vat, CoversMonths = l.CoversMonths
        }).ToList()
    };

    /// <summary>
    /// Copies the fields across, tidying the text, and the lines in order: existing lines are updated in place (so their
    /// audit columns stay), extra ones added and surplus ones removed. Load <paramref name="expense"/> with its lines.
    /// Call only once the input is valid.
    /// </summary>
    public void ApplyTo(Expense expense)
    {
        expense.Date = Date!.Value;
        expense.Supplier = FuelStops.NormaliseName(Supplier);
        expense.InvoiceNumber = string.IsNullOrWhiteSpace(InvoiceNumber) ? null : InvoiceNumber.Trim();
        expense.Mileage = Mileage;
        expense.MileageEstimated = Mileage is not null && MileageEstimated;
        expense.Notes = string.IsNullOrWhiteSpace(Notes) ? null : Notes.Trim();
        expense.MotTestId = MotTestId;
        expense.ServiceRecordId = ServiceRecordId;

        var existing = expense.Lines.OrderBy(l => l.Sequence).ToList();
        for (var i = 0; i < Lines.Count; i++)
        {
            var line = i < existing.Count ? existing[i] : new ExpenseLine();
            line.Sequence = i + 1;
            Lines[i].ApplyTo(line);
            if (i >= existing.Count) expense.Lines.Add(line);
        }
        foreach (var surplus in existing.Skip(Lines.Count)) expense.Lines.Remove(surplus);
    }
}
