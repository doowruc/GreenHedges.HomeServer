namespace GreenHedges.HomeServer.VehicleManager.ViewModels;

/// <summary>One of a vehicle's services, as a choice on the expense form: its date, garage and mileage.</summary>
public sealed record ServiceOption(int Id, DateOnly Date, string Garage, int Mileage, bool MileageEstimated)
{
    /// <summary>E.g. "14/03/2026, Main Dealer, 48,200 miles".</summary>
    public string Label => $"{Date:dd/MM/yyyy}, {Garage}, {Mileage:N0} miles";
}
