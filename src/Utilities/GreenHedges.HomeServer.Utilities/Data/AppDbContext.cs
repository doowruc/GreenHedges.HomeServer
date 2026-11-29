using Microsoft.EntityFrameworkCore;
using GreenHedges.HomeServer.Common.Web.Auth;
using GreenHedges.HomeServer.Common.Web.Data;
using GreenHedges.HomeServer.Utilities.Models;

namespace GreenHedges.HomeServer.Utilities.Data;

/// <remarks>
/// Each signed-in user has their own data. Query filters limit every query to the current user's meters and (through
/// their meter) readings. Saving stamps new meters with the current user's id and fills in every table's audit columns
/// (<see cref="AuditedDbContext"/>). With no signed-in user (e.g. at startup) queries return nothing and saving throws.
/// Use <c>IgnoreQueryFilters()</c> only for deliberate cross-user work.
/// </remarks>
public class AppDbContext(DbContextOptions<AppDbContext> options, CurrentUser? currentUser = null)
    : AuditedDbContext(options, currentUser)
{
    public DbSet<Meter> Meters => Set<Meter>();
    public DbSet<Reading> Readings => Set<Reading>();
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<Statement> Statements => Set<Statement>();
    public DbSet<StatementLine> StatementLines => Set<StatementLine>();
    public DbSet<StatementUpload> StatementUploads => Set<StatementUpload>();
    public DbSet<StatementTariffEntry> StatementTariffs => Set<StatementTariffEntry>();
    public DbSet<StatementVatRate> StatementVatRates => Set<StatementVatRate>();
    public DbSet<StatementVatChange> StatementVatChanges => Set<StatementVatChange>();
    public DbSet<EnteredRate> EnteredRates => Set<EnteredRate>();
    public DbSet<EnteredTariff> EnteredTariffs => Set<EnteredTariff>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        OnBillsCreating(modelBuilder);

        modelBuilder.Entity<Meter>(e =>
        {
            e.HasQueryFilter(m => m.UserId == CurrentUserId);
            e.Property(m => m.Utility).HasConversion<string>().HasMaxLength(30);
            e.Property(m => m.Unit).HasConversion<string>().HasMaxLength(30);
            e.Property(m => m.StartReading).HasPrecision(12, 3);
            e.HasIndex(m => new { m.UserId, m.Utility, m.InstalledOn });
            // Readings are never deleted along with something else: a meter with readings can't be deleted.
            e.HasMany(m => m.Readings)
             .WithOne(r => r.Meter)
             .HasForeignKey(r => r.MeterId)
             .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Reading>(e =>
        {
            e.HasQueryFilter(r => r.Meter!.UserId == CurrentUserId);
            e.Property(r => r.Value).HasPrecision(12, 3);
            e.HasIndex(r => new { r.MeterId, r.Date }).IsUnique();
        });
    }

    /// <summary>
    /// Bills: accounts are the user's; statements are filtered through their account, and lines through their
    /// statement. Deleting a statement deletes its lines; an account with statements can't be deleted.
    /// </summary>
    private void OnBillsCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Account>(e =>
        {
            e.HasQueryFilter(a => a.UserId == CurrentUserId);
            e.Property(a => a.Supplier).HasConversion<string>().HasMaxLength(30);
            e.HasIndex(a => new { a.UserId, a.Supplier }).IsUnique();
            e.HasMany(a => a.Statements)
             .WithOne(s => s.Account)
             .HasForeignKey(s => s.AccountId)
             .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Statement>(e =>
        {
            e.HasQueryFilter(s => s.Account!.UserId == CurrentUserId);
            e.Property(s => s.Vat).HasPrecision(10, 2);
            e.Property(s => s.ReturnToSewer).HasPrecision(5, 2);
            // The same statement can't be imported twice; a re-issued one covers a different period or has a later date.
            e.HasIndex(s => new { s.AccountId, s.StatementDate, s.CoveringFrom, s.CoveringTo }).IsUnique();
            e.HasMany(s => s.Lines)
             .WithOne(l => l.Statement)
             .HasForeignKey(l => l.StatementId)
             .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<StatementLine>(e =>
        {
            e.HasQueryFilter(l => l.Statement!.Account!.UserId == CurrentUserId);
            e.Property(l => l.Utility).HasConversion<string>().HasMaxLength(30);
            e.Property(l => l.Kind).HasConversion<string>().HasMaxLength(30);
            e.Property(l => l.StartReadKind).HasConversion<string>().HasMaxLength(30);
            e.Property(l => l.EndReadKind).HasConversion<string>().HasMaxLength(30);
            e.Property(l => l.Service).HasConversion<string>().HasMaxLength(30);
            e.Property(l => l.Amount).HasPrecision(10, 2);
            e.Property(l => l.Units).HasPrecision(12, 3);
            e.Property(l => l.UnitRate).HasPrecision(9, 3);
            e.Property(l => l.StandingCharge).HasPrecision(9, 3);
            e.Property(l => l.GasUnits).HasPrecision(12, 3);
            e.Property(l => l.PrintedCalorificValue).HasPrecision(5, 2);
            e.Property(l => l.StartRead).HasPrecision(12, 3);
            e.Property(l => l.EndRead).HasPrecision(12, 3);
            e.HasIndex(l => new { l.StatementId, l.Position }).IsUnique();
        });

        // A statement's header facts: filtered through it and deleted with it.
        modelBuilder.Entity<StatementTariffEntry>(e =>
        {
            e.ToTable("StatementTariffs");
            e.HasQueryFilter(t => t.Statement!.Account!.UserId == CurrentUserId);
            e.Property(t => t.Utility).HasConversion<string>().HasMaxLength(30);
            e.Property(t => t.ExitFee).HasPrecision(10, 2);
            e.HasOne(t => t.Statement).WithMany(s => s.Tariffs).HasForeignKey(t => t.StatementId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<StatementVatRate>(e =>
        {
            e.HasQueryFilter(v => v.Statement!.Account!.UserId == CurrentUserId);
            e.Property(v => v.Rate).HasPrecision(5, 2);
            e.Property(v => v.Amount).HasPrecision(10, 2);
            e.HasOne(v => v.Statement).WithMany(s => s.VatRates).HasForeignKey(v => v.StatementId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<StatementVatChange>(e =>
        {
            e.HasQueryFilter(v => v.Statement!.Account!.UserId == CurrentUserId);
            e.Property(v => v.Utility).HasConversion<string>().HasMaxLength(30);
            e.Property(v => v.Rate).HasPrecision(5, 2);
            e.HasOne(v => v.Statement).WithMany(s => s.VatChanges).HasForeignKey(v => v.StatementId).OnDelete(DeleteBehavior.Cascade);
        });

        // Entered by hand: filtered through their account; an account with any can't be deleted.
        modelBuilder.Entity<EnteredRate>(e =>
        {
            e.HasQueryFilter(r => r.Account!.UserId == CurrentUserId);
            e.Property(r => r.Utility).HasConversion<string>().HasMaxLength(30);
            e.Property(r => r.Kind).HasConversion<string>().HasMaxLength(30);
            e.Property(r => r.Value).HasPrecision(9, 3);
            e.Property(r => r.Service).HasConversion<string>().HasMaxLength(30);
            // No filter: SQL Server would otherwise leave out rows with no service (energy's) and not keep them unique.
            e.HasIndex(r => new { r.AccountId, r.Utility, r.Service, r.Kind, r.From }).IsUnique().HasFilter(null);
            e.HasOne(r => r.Account).WithMany().HasForeignKey(r => r.AccountId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<EnteredTariff>(e =>
        {
            e.HasQueryFilter(t => t.Account!.UserId == CurrentUserId);
            e.Property(t => t.Utility).HasConversion<string>().HasMaxLength(30);
            e.Property(t => t.ExitFee).HasPrecision(10, 2);
            e.HasIndex(t => new { t.AccountId, t.Utility, t.StartsOn });
            e.HasOne(t => t.Account).WithMany().HasForeignKey(t => t.AccountId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<StatementUpload>(e =>
        {
            e.HasQueryFilter(u => u.UserId == CurrentUserId);
            e.HasIndex(u => u.UserId);
        });
    }
}
