using Microsoft.EntityFrameworkCore;
using GreenHedges.HomeServer.Common.Web.Auth;
using GreenHedges.HomeServer.Common.Web.Data;
using GreenHedges.HomeServer.VehicleManager.Models;

namespace GreenHedges.HomeServer.VehicleManager.Data;

/// <remarks>
/// Each signed-in user has their own data. Query filters limit every query to the current user's
/// owners, vehicles, fuel brands and stations, settings, (through their owner) insurance policies and their vehicles, and (through their vehicle) fill-ups and their stops,
/// service records, expenses and their lines, MOT tests and their defects, and sent reminders.
/// Saving stamps new user-owned rows with the current user's id and fills in every table's audit columns
/// (<see cref="AuditedDbContext"/>). With no signed-in user (e.g. at startup) queries return nothing and saving throws. Use
/// <c>IgnoreQueryFilters()</c> only for deliberate cross-user work.
/// </remarks>
public class AppDbContext(DbContextOptions<AppDbContext> options, CurrentUser? currentUser = null)
    : AuditedDbContext(options, currentUser)
{
    public DbSet<Owner> Owners => Set<Owner>();
    public DbSet<Vehicle> Vehicles => Set<Vehicle>();
    public DbSet<FuelEntry> FuelEntries => Set<FuelEntry>();
    public DbSet<FuelEntryStop> FuelEntryStops => Set<FuelEntryStop>();
    public DbSet<FuelBrand> FuelBrands => Set<FuelBrand>();
    public DbSet<FuelStation> FuelStations => Set<FuelStation>();
    public DbSet<UserSettings> UserSettings => Set<UserSettings>();
    public DbSet<SentReminder> SentReminders => Set<SentReminder>();
    public DbSet<ServiceRecord> ServiceRecords => Set<ServiceRecord>();
    public DbSet<VehicleValuation> VehicleValuations => Set<VehicleValuation>();
    public DbSet<MotTest> MotTests => Set<MotTest>();
    public DbSet<InsurancePolicy> InsurancePolicies => Set<InsurancePolicy>();
    public DbSet<InsurancePolicyVehicle> InsurancePolicyVehicles => Set<InsurancePolicyVehicle>();
    public DbSet<MotDefect> MotDefects => Set<MotDefect>();
    public DbSet<Claim> Claims => Set<Claim>();
    public DbSet<InsurancePolicyDriver> InsurancePolicyDrivers => Set<InsurancePolicyDriver>();
    public DbSet<Expense> Expenses => Set<Expense>();
    public DbSet<ExpenseLine> ExpenseLines => Set<ExpenseLine>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Owner>(e =>
        {
            e.HasQueryFilter(o => o.UserId == CurrentUserId);
            e.HasIndex(o => new { o.UserId, o.Name }).IsUnique();
            e.HasMany(o => o.Vehicles)
             .WithOne(v => v.Owner)
             .HasForeignKey(v => v.OwnerId)
             .OnDelete(DeleteBehavior.Restrict);
            // Like vehicles: an owner with policies can't be deleted.
            e.HasMany(o => o.InsurancePolicies)
             .WithOne(p => p.Owner)
             .HasForeignKey(p => p.OwnerId)
             .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Vehicle>(e =>
        {
            e.HasQueryFilter(v => v.UserId == CurrentUserId);
            e.Property(v => v.Type).HasConversion<string>().HasMaxLength(20);
            e.Property(v => v.FuelType).HasConversion<string>().HasMaxLength(20);
            e.Property(v => v.DisposalMethod).HasConversion<string>().HasMaxLength(20);
            e.Property(v => v.PurchasePrice).HasPrecision(10, 2);
            e.Property(v => v.DisposalPrice).HasPrecision(10, 2);
            e.HasIndex(v => new { v.UserId, v.RegistrationNumber }).IsUnique();
            e.HasMany(v => v.FuelEntries)
             .WithOne(f => f.Vehicle)
             .HasForeignKey(f => f.VehicleId)
             .OnDelete(DeleteBehavior.Cascade);
            e.HasMany(v => v.ServiceRecords)
             .WithOne(s => s.Vehicle)
             .HasForeignKey(s => s.VehicleId)
             .OnDelete(DeleteBehavior.Cascade);
            e.HasMany(v => v.Expenses)
             .WithOne(x => x.Vehicle)
             .HasForeignKey(x => x.VehicleId)
             .OnDelete(DeleteBehavior.Cascade);
            e.HasMany(v => v.Valuations)
             .WithOne(s => s.Vehicle)
             .HasForeignKey(s => s.VehicleId)
             .OnDelete(DeleteBehavior.Cascade);
            // Deleting a vehicle takes it off its policies; the policies stay with their owner.
            e.HasMany(v => v.InsurancePeriods)
             .WithOne(p => p.Vehicle)
             .HasForeignKey(p => p.VehicleId)
             .OnDelete(DeleteBehavior.Cascade);
            e.HasMany(v => v.MotTests)
             .WithOne(t => t.Vehicle)
             .HasForeignKey(t => t.VehicleId)
             .OnDelete(DeleteBehavior.Cascade);
            e.HasMany<SentReminder>()
             .WithOne(r => r.Vehicle)
             .HasForeignKey(r => r.VehicleId)
             .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ServiceRecord>(e =>
        {
            e.HasQueryFilter(s => s.Vehicle!.UserId == CurrentUserId);
            e.HasIndex(s => new { s.VehicleId, s.Date });
        });

        modelBuilder.Entity<Expense>(e =>
        {
            e.HasQueryFilter(x => x.Vehicle!.UserId == CurrentUserId);
            e.HasIndex(x => new { x.VehicleId, x.Date });
            // No action in the database (SQL Server refuses a second cascade path from the vehicle); EF clears the
            // link on tracked expenses when their test is removed, and MotTests.SyncAsync loads them so it can.
            e.HasOne(x => x.MotTest).WithMany().HasForeignKey(x => x.MotTestId).OnDelete(DeleteBehavior.ClientSetNull);
            // The same for services: the service Delete page unlinks them first.
            e.HasOne(x => x.ServiceRecord).WithMany().HasForeignKey(x => x.ServiceRecordId).OnDelete(DeleteBehavior.ClientSetNull);
            e.HasMany(x => x.Lines)
             .WithOne(l => l.Expense)
             .HasForeignKey(l => l.ExpenseId)
             .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ExpenseLine>(e =>
        {
            e.HasQueryFilter(l => l.Expense!.Vehicle!.UserId == CurrentUserId);
            e.HasIndex(l => new { l.ExpenseId, l.Sequence }).IsUnique();
            e.Property(l => l.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(l => l.Category).HasConversion<string>().HasMaxLength(20);
            e.Property(l => l.Quantity).HasPrecision(8, 2);
            e.Property(l => l.Net).HasPrecision(10, 2);
            e.Property(l => l.Vat).HasPrecision(10, 2);
        });

        modelBuilder.Entity<VehicleValuation>(e =>
        {
            e.HasQueryFilter(v => v.Vehicle!.UserId == CurrentUserId);
            e.HasIndex(v => new { v.VehicleId, v.Date });
            e.Property(v => v.Value).HasPrecision(10, 2);
            e.Property(v => v.Type).HasConversion<string>().HasMaxLength(20);
            e.Property(v => v.Grade).HasConversion<string>().HasMaxLength(20);
            e.Property(v => v.Source).HasConversion<string>().HasMaxLength(20);
        });

        modelBuilder.Entity<InsurancePolicy>(e =>
        {
            e.HasQueryFilter(p => p.Owner!.UserId == CurrentUserId);
            e.HasIndex(p => new { p.OwnerId, p.EndDate });
            // UK wall-clock times to the minute, as on the policy schedule.
            e.Property(p => p.StartDate).HasColumnType("datetime2(0)");
            e.Property(p => p.EndDate).HasColumnType("datetime2(0)");
            e.Property(p => p.Cover).HasConversion<string>().HasMaxLength(30);
            e.Property(p => p.Premium).HasPrecision(10, 2);
            e.Property(p => p.Excess).HasPrecision(10, 2);
            e.HasMany(p => p.Vehicles)
             .WithOne(v => v.Policy)
             .HasForeignKey(v => v.InsurancePolicyId)
             .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<InsurancePolicyDriver>(e =>
        {
            e.HasQueryFilter(d => d.Policy!.Owner!.UserId == CurrentUserId);
            e.HasIndex(d => new { d.InsurancePolicyId, d.OwnerId }).IsUnique();
            e.HasOne(d => d.Policy).WithMany(p => p.Drivers).HasForeignKey(d => d.InsurancePolicyId).OnDelete(DeleteBehavior.Cascade);
            // Deleting an owner takes them off the policies they're a named driver on.
            e.HasOne(d => d.Owner).WithMany().HasForeignKey(d => d.OwnerId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<InsurancePolicyVehicle>(e =>
        {
            e.HasQueryFilter(v => v.Policy!.Owner!.UserId == CurrentUserId);
            e.HasIndex(v => new { v.InsurancePolicyId, v.From });
            e.HasIndex(v => new { v.VehicleId, v.To });
            e.Property(v => v.From).HasColumnType("datetime2(0)");
            e.Property(v => v.To).HasColumnType("datetime2(0)");
            e.Property(v => v.Adjustment).HasPrecision(10, 2);
        });

        modelBuilder.Entity<Claim>(e =>
        {
            e.HasQueryFilter(c => c.Owner!.UserId == CurrentUserId);
            e.HasIndex(c => new { c.OwnerId, c.Date });
            e.Property(c => c.Type).HasConversion<string>().HasMaxLength(20);
            e.Property(c => c.Fault).HasConversion<string>().HasMaxLength(20);
            e.Property(c => c.TotalValue).HasPrecision(10, 2);
            // An owner with claims can't be deleted; a vehicle's go with it; a deleted policy's are kept, unlinked.
            e.HasOne(c => c.Owner).WithMany(o => o.Claims).HasForeignKey(c => c.OwnerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(c => c.Vehicle).WithMany().HasForeignKey(c => c.VehicleId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(c => c.InsurancePolicy).WithMany().HasForeignKey(c => c.InsurancePolicyId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<MotTest>(e =>
        {
            e.HasQueryFilter(t => t.Vehicle!.UserId == CurrentUserId);
            e.HasIndex(t => new { t.VehicleId, t.CompletedDate });
            e.HasMany(t => t.Defects)
             .WithOne(d => d.MotTest)
             .HasForeignKey(d => d.MotTestId)
             .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MotDefect>(e =>
        {
            e.HasQueryFilter(d => d.MotTest!.Vehicle!.UserId == CurrentUserId);
            e.HasIndex(d => new { d.MotTestId, d.Sequence }).IsUnique();
        });

        modelBuilder.Entity<SentReminder>(e =>
        {
            e.HasQueryFilter(r => r.Vehicle!.UserId == CurrentUserId);
            e.Property(r => r.Kind).HasConversion<string>().HasMaxLength(20);
            // Unfiltered, so date-based reminders (no mileage) are unique too: SQL Server's unique index counts NULLs as equal.
            e.HasIndex(r => new { r.VehicleId, r.Kind, r.DueDate, r.DueMileage, r.DaysBefore }).IsUnique().HasFilter(null);
        });

        modelBuilder.Entity<FuelEntry>(e =>
        {
            e.HasQueryFilter(f => f.Vehicle!.UserId == CurrentUserId);
            e.HasIndex(f => new { f.VehicleId, f.Date });
            e.Property(f => f.Litres).HasPrecision(8, 3);
            e.Property(f => f.CostPerLitre).HasPrecision(6, 3);
            e.Property(f => f.VoucherPerLitre).HasPrecision(6, 3);
            e.Property(f => f.TripAverageMpg).HasPrecision(5, 1);
            e.Property(f => f.TripMiles).HasPrecision(7, 1);
            e.HasMany(f => f.Stops)
             .WithOne(s => s.FuelEntry)
             .HasForeignKey(s => s.FuelEntryId)
             .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<FuelEntryStop>(e =>
        {
            e.HasQueryFilter(s => s.FuelEntry!.Vehicle!.UserId == CurrentUserId);
            e.HasIndex(s => new { s.FuelEntryId, s.Sequence }).IsUnique();
        });

        // Brands with stations, and stations in use, can't be deleted; merge them instead (Pages/Places).
        modelBuilder.Entity<FuelBrand>(e =>
        {
            e.HasQueryFilter(b => b.UserId == CurrentUserId);
            e.HasIndex(b => new { b.UserId, b.Name }).IsUnique();
            e.HasMany(b => b.Stations)
             .WithOne(s => s.FuelBrand)
             .HasForeignKey(s => s.FuelBrandId)
             .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<FuelStation>(e =>
        {
            e.HasQueryFilter(s => s.UserId == CurrentUserId);
            e.HasIndex(s => new { s.FuelBrandId, s.Name }).IsUnique();
            e.HasMany(s => s.Stops)
             .WithOne(st => st.FuelStation)
             .HasForeignKey(st => st.FuelStationId)
             .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<UserSettings>(e =>
        {
            e.HasQueryFilter(s => s.UserId == CurrentUserId);
            e.HasIndex(s => s.UserId).IsUnique();
        });
    }
}
