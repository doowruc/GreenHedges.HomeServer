using GreenHedges.HomeServer.VehicleManager.Models;

namespace GreenHedges.HomeServer.VehicleManager.Services;

/// <summary>The three parts of a vehicle's cost of ownership.</summary>
public enum CostGroup
{
    /// <summary>Fill-ups.</summary>
    Fuel,
    /// <summary>Servicing, repairs, tyres, disposables and anything else an expense line is for.</summary>
    Maintenance,
    /// <summary>What comes round each year: MOT, tax, breakdown cover, and insurance from the policies.</summary>
    Annual
}

/// <summary>
/// Something a vehicle cost, spread evenly by day from <see cref="From"/> to <see cref="To"/> (both included): a
/// fill-up or maintenance on its one day, an annual cost over what it covers.
/// </summary>
public sealed record Cost(int VehicleId, CostGroup Group, DateOnly From, DateOnly To, decimal Amount)
{
    public int Days => To.DayNumber - From.DayNumber + 1;

    /// <summary>The part of it that falls between <paramref name="from"/> and <paramref name="to"/> (both included).</summary>
    public decimal Between(DateOnly from, DateOnly to)
    {
        var start = From > from ? From : from;
        var end = To < to ? To : to;
        if (end < start) return 0;
        return end == To && start == From ? Amount : Amount * (end.DayNumber - start.DayNumber + 1) / Days;
    }

    /// <summary>Which group an expense line's category counts in.</summary>
    public static CostGroup GroupFor(ExpenseCategory category) =>
        category is ExpenseCategory.Mot or ExpenseCategory.Tax or ExpenseCategory.BreakdownCover ? CostGroup.Annual : CostGroup.Maintenance;
}
