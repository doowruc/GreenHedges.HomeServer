using GreenHedges.HomeServer.VehicleManager.Models;

namespace GreenHedges.HomeServer.VehicleManager.ViewModels;

public class ExpenseLineView
{
    public ExpenseLineKind Kind { get; init; }
    public ExpenseCategory Category { get; init; }
    public string Description { get; init; } = string.Empty;
    public string? PartNumber { get; init; }
    public decimal Quantity { get; init; }
    public decimal Net { get; init; }
    public decimal Vat { get; init; }
    public int? CoversMonths { get; init; }
    public decimal Total => Net + Vat;
}
