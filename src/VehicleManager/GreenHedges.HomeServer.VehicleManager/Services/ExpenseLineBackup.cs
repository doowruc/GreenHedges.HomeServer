using GreenHedges.HomeServer.VehicleManager.Models;

namespace GreenHedges.HomeServer.VehicleManager.Services;

public sealed record ExpenseLineBackup : BackupRow
{
    public required int ExpenseId { get; init; }
    public required int Sequence { get; init; }
    public required ExpenseLineKind Kind { get; init; }
    public required ExpenseCategory Category { get; init; }
    public required string Description { get; set; }
    public string? PartNumber { get; set; }
    public required decimal Quantity { get; init; }
    public required decimal Net { get; init; }
    public decimal Vat { get; init; }
}
