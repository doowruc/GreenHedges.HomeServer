namespace GreenHedges.HomeServer.VehicleManager.Models;

/// <summary>
/// What an expense line was for (names: <c>ExpenseView.CategoryName</c>; cost-of-ownership group:
/// <c>CostGroups.For</c>). Insurance isn't one: premiums are on the insurance policies, so a running-costs total
/// would count them twice. Nor are parking, tolls or cleaning: they're the cost of using a vehicle, not of having one.
/// </summary>
public enum ExpenseCategory
{
    Mot,
    Servicing,
    Repair,
    Tyres,
    /// <summary>Wipers, washer fluid, bulbs, oil top-ups and the like.</summary>
    Disposables,
    /// <summary>Vehicle tax; its line's <c>CoversMonths</c> says how long a payment covers.</summary>
    Tax,
    BreakdownCover,
    Other
}
