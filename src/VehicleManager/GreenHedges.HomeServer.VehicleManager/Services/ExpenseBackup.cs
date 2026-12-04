namespace GreenHedges.HomeServer.VehicleManager.Services;

public sealed record ExpenseBackup : BackupRow
{
    public required int Id { get; init; }
    public required int VehicleId { get; init; }
    public required DateOnly Date { get; init; }
    public required string Supplier { get; set; }
    public string? InvoiceNumber { get; set; }
    public int? Mileage { get; init; }
    public bool MileageEstimated { get; init; }
    public string? Notes { get; init; }
    /// <summary>The MOT test it was for: an id among the backup's MOT tests, for the same vehicle.</summary>
    public int? MotTestId { get; init; }
    /// <summary>The service it was for: an id among the backup's services, for the same vehicle.</summary>
    public int? ServiceRecordId { get; init; }
}
