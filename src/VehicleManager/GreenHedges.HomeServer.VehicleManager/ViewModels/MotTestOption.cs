namespace GreenHedges.HomeServer.VehicleManager.ViewModels;

/// <summary>One of a vehicle's MOT tests, as a choice on the expense form: its UK date, result and mileage (in miles).</summary>
public sealed record MotTestOption(int Id, DateOnly Date, bool Passed, int? Miles)
{
    /// <summary>E.g. "03/12/2026, pass, 98,765 miles".</summary>
    public string Label => $"{Date:dd/MM/yyyy}, {(Passed ? "pass" : "fail")}" + (Miles is { } miles ? $", {miles:N0} miles" : "");
}
