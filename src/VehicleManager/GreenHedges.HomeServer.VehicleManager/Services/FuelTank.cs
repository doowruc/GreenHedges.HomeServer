namespace GreenHedges.HomeServer.VehicleManager.Services;

/// <summary>A full fill-up's litres and cost together with the <see cref="PartialFills"/> partial fill-ups before it.</summary>
public sealed record FuelTank(decimal Litres, decimal Cost, int PartialFills);
