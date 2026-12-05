using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using GreenHedges.HomeServer.VehicleManager.Models;
using GreenHedges.HomeServer.VehicleManager.Data;
using GreenHedges.HomeServer.VehicleManager.Services;
using GreenHedges.HomeServer.VehicleManager.ViewModels;

namespace GreenHedges.HomeServer.VehicleManager.Pages.FuelLog;

/// <summary>Shared plumbing for the Create and Edit fill-up pages.</summary>
public abstract class FuelFormPageModel(AppDbContext db, FuelStops stops) : PageModel
{
    /// <summary>The previous fill-up's date and odometer reading.</summary>
    public record PreviousFillUp(DateOnly Date, int? Odometer);

    protected AppDbContext Db => db;
    protected FuelStops Stops => stops;

    [BindProperty]
    public FuelEntryInput Entry { get; set; } = new();

    public List<SelectListItem> VehicleOptions { get; private set; } = [];
    public List<string> Brands { get; private set; } = [];

    /// <summary>
    /// Brand name (lower case) → its station names. The form suggests only the typed brand's stations,
    /// and none for a new brand.
    /// </summary>
    public Dictionary<string, List<string>> StationsByBrand { get; private set; } = [];

    /// <summary>The fill-up before this one for the selected vehicle (for odometer hints).</summary>
    public PreviousFillUp? PreviousEntry { get; private set; }

    /// <summary>
    /// The litres of the partial fill-ups since the vehicle's last full one before this (0 if none): a full fill-up's
    /// MPG covers them too (<see cref="FuelTanks"/>), so the form's preview adds them.
    /// </summary>
    public decimal PendingPartialLitres { get; private set; }

    /// <summary>The odometer readings it's checked against (<see cref="OdometerCheck"/>); the form's script checks the same.</summary>
    public OdometerCheck.Reading? PreviousReading { get; private set; }
    public OdometerCheck.Reading? NextReading { get; private set; }
    public OdometerCheck.Reading? LastFullReading { get; private set; }

    /// <summary>After a save with an odd odometer reading: what's odd about it. The form asks to save anyway.</summary>
    public List<string> OdometerWarnings { get; private set; } = [];

    /// <summary>
    /// Posted by the form's Save anyway button: the <see cref="ReadingKey"/> the warnings were for. A save with
    /// anything checked changed since is checked again.
    /// </summary>
    [BindProperty]
    public string? ConfirmedReading { get; set; }

    public string ReadingKey => $"{Entry.VehicleId}|{Entry.Date:yyyy-MM-dd}|{Entry.Odometer}|{Entry.TripMiles}|{Entry.PartialFill}";

    /// <param name="editingId">The fill-up being edited, so it isn't treated as its own previous fill-up.</param>
    protected async Task LoadLookupsAsync(int? editingId = null)
    {
        // Not vehicles disposed of, except the one already chosen (editing an old fill-up).
        var current = Vehicle.CurrentOn(Reminders.UkToday());
        VehicleOptions = await db.Vehicles.Where(current).Union(db.Vehicles.Where(v => v.Id == Entry.VehicleId))
            .OrderBy(v => v.Make).ThenBy(v => v.Model)
            .Select(v => new SelectListItem($"{v.Make} {v.Model} ({v.RegistrationNumber})", v.Id.ToString()))
            .ToListAsync();

        Brands = await db.FuelBrands.OrderBy(b => b.Name).Select(b => b.Name).ToListAsync();
        var stations = await db.FuelStations.OrderBy(s => s.Name)
            .Select(s => new { s.Name, Brand = s.FuelBrand!.Name }).ToListAsync();
        StationsByBrand = stations.GroupBy(s => s.Brand.ToLowerInvariant())
            .ToDictionary(g => g.Key, g => g.Select(s => s.Name).ToList());

        // The form always shows at least one brand/station row.
        if (Entry.Stops.Count == 0) Entry.Stops.Add(new FuelStopInput());

        await LoadReadingsAsync(editingId);
    }

    /// <summary>The vehicle's fill-ups either side of this one: in date order, then as added (a new one goes last on its day).</summary>
    private async Task LoadReadingsAsync(int? editingId)
    {
        if (Entry.VehicleId == 0) return;
        var (date, vehicleId) = (Entry.Date, Entry.VehicleId);
        var others = db.FuelEntries.Where(f => f.VehicleId == vehicleId && f.Id != editingId);
        var before = others.Where(f => f.Date < date || (f.Date == date && (editingId == null || f.Id < editingId)))
            .OrderByDescending(f => f.Date).ThenByDescending(f => f.Id);
        var after = others.Where(f => f.Date > date || (f.Date == date && editingId != null && f.Id > editingId))
            .OrderBy(f => f.Date).ThenBy(f => f.Id);

        PreviousEntry = await before.Select(f => new PreviousFillUp(f.Date, f.Odometer)).FirstOrDefaultAsync();
        PreviousReading = await before.Where(f => f.Odometer != null)
            .Select(f => new OdometerCheck.Reading(f.Date, f.Odometer!.Value)).FirstOrDefaultAsync();
        NextReading = await after.Where(f => f.Odometer != null)
            .Select(f => new OdometerCheck.Reading(f.Date, f.Odometer!.Value)).FirstOrDefaultAsync();
        // The trip was reset at the last full fill-up, so without a reading there, there's nothing to compare it with.
        var lastFull = await before.Where(f => !f.PartialFill).Select(f => new { f.Date, f.Odometer }).FirstOrDefaultAsync();
        LastFullReading = lastFull?.Odometer is { } odometer ? new OdometerCheck.Reading(lastFull.Date, odometer) : null;

        var latest = await before.Select(f => new { f.PartialFill, f.Litres }).Take(50).ToListAsync();
        PendingPartialLitres = latest.TakeWhile(f => f.PartialFill).Sum(f => f.Litres);
    }

    /// <summary>
    /// Whether the odometer reading looks wrong and hasn't been confirmed with Save anyway: if so, the page shows the
    /// form again with <see cref="OdometerWarnings"/> (call <see cref="LoadLookupsAsync"/> first). Call once the input is valid.
    /// </summary>
    protected async Task<bool> NeedsOdometerConfirmationAsync(int? editingId = null)
    {
        await LoadReadingsAsync(editingId);
        OdometerWarnings = OdometerCheck.Warnings(Entry.Odometer, Entry.TripMiles, PreviousReading, NextReading, LastFullReading);
        if (ConfirmedReading == ReadingKey) OdometerWarnings = [];
        return OdometerWarnings.Count > 0;
    }

    protected async Task ValidateAsync()
    {
        var vehicle = await db.Vehicles.Where(v => v.Id == Entry.VehicleId)
            .Select(v => new { v.DisposalMethod, v.DisposedDate }).FirstOrDefaultAsync();
        if (vehicle is null)
            ModelState.AddModelError("Entry.VehicleId", "Choose a vehicle.");
        else if (vehicle.DisposedDate is { } gone && Entry.Date > gone)
            ModelState.AddModelError("Entry.Date", $"The vehicle was {VehicleView.DisposalNames(vehicle.DisposalMethod!.Value).ToLowerInvariant()} on {gone:dd/MM/yyyy}.");
        if (Entry.VoucherPerLitre is { } voucher && voucher >= Entry.CostPerLitre)
            ModelState.AddModelError("Entry.VoucherPerLitre", "Voucher discount must be less than the price per litre.");
        if (Entry.Date > DateOnly.FromDateTime(DateTime.Today.AddDays(1)))
            ModelState.AddModelError("Entry.Date", "Date can't be in the future.");
        await stops.ValidateAsync(Entry.Stops, ModelState, "Entry.Stops");
    }
}
