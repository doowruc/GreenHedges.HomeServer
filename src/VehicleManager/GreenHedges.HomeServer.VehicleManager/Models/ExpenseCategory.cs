namespace GreenHedges.HomeServer.VehicleManager.Models;

/// <summary>
/// What an expense line was for (names: <c>ExpenseView.CategoryName</c>). Insurance isn't one: premiums are on the
/// insurance policies, so a running-costs total would count them twice.
/// </summary>
public enum ExpenseCategory
{
    Mot,
    Servicing,
    Repair,
    Tyres,
    Tax,
    ParkingAndTolls,
    BreakdownCover,
    Cleaning,
    Other
}
