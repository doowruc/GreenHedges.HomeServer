namespace GreenHedges.HomeServer.Utilities.Services.Bills;

/// <summary>Loads the readings, statements and rates, and works out the costs (<see cref="UtilityCosts"/>) for electricity and gas.</summary>
public class CostsLoader(UtilityReadings readings, TariffRates rates)
{
    /// <summary>A utility's costs; null for one statements aren't read for (water), or with no statements.</summary>
    public async Task<UtilityCostsResult?> LoadAsync(Models.UtilityType utility) =>
        TariffHistory.Utilities.Contains(utility) ? (await LoadAsync([utility])).GetValueOrDefault(utility) : null;

    /// <summary>Electricity's and gas's costs, by utility; empty with no statements.</summary>
    public Task<Dictionary<Models.UtilityType, UtilityCostsResult>> LoadAllAsync() => LoadAsync(TariffHistory.Utilities);

    private async Task<Dictionary<Models.UtilityType, UtilityCostsResult>> LoadAsync(Models.UtilityType[] utilities)
    {
        var view = await rates.LoadAsync();
        if (view.Statements == 0) return [];
        var histories = await readings.LoadAllAsync();
        return utilities.ToDictionary(u => u, u => UtilityCosts.Work(u, histories.Single(h => h.Utility == u).Rows, view.Contents,
            view.Utilities.Single(r => r.Utility == u)));
    }
}
