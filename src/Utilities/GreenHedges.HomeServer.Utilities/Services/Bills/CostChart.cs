using System.Globalization;
using System.Text.Json;

namespace GreenHedges.HomeServer.Utilities.Services.Bills;

/// <summary>The data for a utility's cost a month chart (wwwroot/js/utility-chart.js), as JSON for a canvas's data attribute.</summary>
public static class CostChart
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly CultureInfo EnGb = CultureInfo.GetCultureInfo("en-GB");

    /// <summary>
    /// Each month's cost, oldest first: billed (less credits) and calculated, each over the days it's for, and whether
    /// the month is only partly covered. Null with fewer than two months: nothing to compare.
    /// </summary>
    public static string? For(UtilityCostsResult costs)
    {
        if (costs.Months.Count < 2) return null;
        return JsonSerializer.Serialize(new
        {
            months = costs.Months.OrderBy(m => m.First).Select(m => new
            {
                label = m.First.ToString("MMM yy", EnGb),
                billed = m.BilledLessCredits is { } b ? Math.Round(b, 2, MidpointRounding.AwayFromZero) : (decimal?)null,
                calculated = m.Calculated is { } c ? Math.Round(c, 2, MidpointRounding.AwayFromZero) : (decimal?)null,
                part = !m.Whole
            })
        }, Json);
    }
}
