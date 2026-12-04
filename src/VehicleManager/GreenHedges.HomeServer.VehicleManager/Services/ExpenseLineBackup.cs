using System.Text.Json;
using System.Text.Json.Serialization;
using GreenHedges.HomeServer.VehicleManager.Models;

namespace GreenHedges.HomeServer.VehicleManager.Services;

public sealed record ExpenseLineBackup : BackupRow
{
    public required int ExpenseId { get; init; }
    public required int Sequence { get; init; }
    public required ExpenseLineKind Kind { get; init; }
    /// <summary>Parking &amp; tolls and Cleaning, in backups from before they were dropped, read as Other.</summary>
    [JsonConverter(typeof(ExpenseCategoryBackupConverter))]
    public required ExpenseCategory Category { get; init; }
    public required string Description { get; set; }
    public string? PartNumber { get; set; }
    public required decimal Quantity { get; init; }
    public required decimal Net { get; init; }
    public decimal Vat { get; init; }
    /// <summary>A Tax line's months covered (12, 6 or 1; 12 if missing, from older backups); null on other lines.</summary>
    public int? CoversMonths { get; init; }
}

/// <summary>Reads an expense category by name, taking the dropped ParkingAndTolls and Cleaning as Other.</summary>
public sealed class ExpenseCategoryBackupConverter : JsonConverter<ExpenseCategory>
{
    private static readonly JsonStringEnumConverter<ExpenseCategory> Names = new();

    public override ExpenseCategory Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String && reader.GetString() is "ParkingAndTolls" or "Cleaning"
            ? ExpenseCategory.Other
            : ((JsonConverter<ExpenseCategory>)Names.CreateConverter(typeToConvert, options)).Read(ref reader, typeToConvert, options);

    public override void Write(Utf8JsonWriter writer, ExpenseCategory value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}
