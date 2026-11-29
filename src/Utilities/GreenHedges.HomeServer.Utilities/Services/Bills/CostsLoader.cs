namespace GreenHedges.HomeServer.Utilities.Services.Bills;

/// <summary>Loads the readings, statements and rates, and works out the costs (<see cref="UtilityCosts"/>) for each utility.</summary>
public class CostsLoader(UtilityReadings readings, TariffRates rates)
{
    /// <summary>A utility's costs; null with no statements charging it.</summary>
    public async Task<UtilityCostsResult?> LoadAsync(Models.UtilityType utility) =>
        TariffHistory.Utilities.Contains(utility) ? (await LoadAsync([utility])).GetValueOrDefault(utility) : null;

    /// <summary>The costs of each utility statements charge.</summary>
    public Task<Dictionary<Models.UtilityType, UtilityCostsResult>> LoadAllAsync() => LoadAsync(TariffHistory.Utilities);

    private async Task<Dictionary<Models.UtilityType, UtilityCostsResult>> LoadAsync(Models.UtilityType[] utilities)
    {
        var view = await rates.LoadAsync();
        if (view.Statements == 0) return [];
        var histories = await readings.LoadAllAsync();
        // Only the utilities statements charge: water's costs once its statements are imported.
        return utilities.Where(u => view.Contents.Any(s => s.Charges.Any(c => c.Utility == u)))
            .ToDictionary(u => u, u => UtilityCosts.Work(u, histories.Single(h => h.Utility == u).Rows, view.Contents,
                view.Utilities.Where(r => r.Utility == u).ToList()));
    }
}
