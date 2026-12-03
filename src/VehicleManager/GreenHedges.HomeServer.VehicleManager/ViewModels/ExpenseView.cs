using System.Linq.Expressions;
using GreenHedges.HomeServer.VehicleManager.Models;

namespace GreenHedges.HomeServer.VehicleManager.ViewModels;

/// <summary>An expense with its lines in order, and its totals (worked out from the lines, never stored).</summary>
public class ExpenseView
{
    public int Id { get; init; }
    public int VehicleId { get; init; }
    public DateOnly Date { get; init; }
    public string Supplier { get; init; } = string.Empty;
    public string? InvoiceNumber { get; init; }
    public int? Mileage { get; init; }
    public bool MileageEstimated { get; init; }
    public string? Notes { get; init; }
    public List<ExpenseLineView> Lines { get; init; } = [];

    public decimal Net => Lines.Sum(l => l.Net);
    public decimal Vat => Lines.Sum(l => l.Vat);
    public decimal Total => Net + Vat;

    /// <summary>Its lines' categories, in the order they first appear.</summary>
    public IEnumerable<ExpenseCategory> Categories => Lines.Select(l => l.Category).Distinct();

    /// <summary>E.g. "MOT, Repair".</summary>
    public string CategoryNames => string.Join(", ", Categories.Select(CategoryName));

    public static string CategoryName(ExpenseCategory category) => category switch
    {
        ExpenseCategory.Mot => "MOT",
        ExpenseCategory.ParkingAndTolls => "Parking & tolls",
        ExpenseCategory.BreakdownCover => "Breakdown cover",
        _ => category.ToString()
    };

    public static readonly Expression<Func<Expense, ExpenseView>> Projection = x => new ExpenseView
    {
        Id = x.Id,
        VehicleId = x.VehicleId,
        Date = x.Date,
        Supplier = x.Supplier,
        InvoiceNumber = x.InvoiceNumber,
        Mileage = x.Mileage,
        MileageEstimated = x.MileageEstimated,
        Notes = x.Notes,
        Lines = x.Lines.OrderBy(l => l.Sequence).Select(l => new ExpenseLineView
        {
            Kind = l.Kind, Category = l.Category, Description = l.Description, PartNumber = l.PartNumber,
            Quantity = l.Quantity, Net = l.Net, Vat = l.Vat
        }).ToList()
    };
}
