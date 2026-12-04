namespace GreenHedges.HomeServer.VehicleManager.Services;

/// <summary>Miles driven and what they cost (from <see cref="CostPerMile"/>); add them up for several vehicles.</summary>
public sealed record MileCost(decimal Cost, int Miles)
{
    public static readonly MileCost None = new(0, 0);

    /// <summary>The cost per mile in pence, to 0.1p; null without miles.</summary>
    public decimal? PencePerMile => Miles > 0 ? Math.Round(Cost * 100 / Miles, 1) : null;

    public static MileCost operator +(MileCost a, MileCost b) => new(a.Cost + b.Cost, a.Miles + b.Miles);
}
