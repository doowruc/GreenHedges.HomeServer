using Microsoft.EntityFrameworkCore;
using GreenHedges.HomeServer.Common.Web.Data;
using GreenHedges.HomeServer.VehicleManager.Data;
using GreenHedges.HomeServer.VehicleManager.Models;

namespace GreenHedges.HomeServer.VehicleManager.Services;

/// <summary>Backs up and restores everything the signed-in user owns (see <see cref="BackupFile"/>).</summary>
public class BackupService(AppDbContext db)
{
    public async Task<BackupCounts> CountAsync() => new(
        await db.Owners.CountAsync(), await db.Vehicles.CountAsync(), await db.FuelBrands.CountAsync(),
        await db.FuelStations.CountAsync(), await db.FuelEntries.CountAsync(), await db.ServiceRecords.CountAsync(), await db.Expenses.CountAsync());

    public async Task<BackupFile> CreateAsync() => new()
    {
        Format = BackupFile.FormatName,
        Version = BackupFile.CurrentVersion,
        CreatedDate = DateTime.UtcNow,
        Owners = await db.Owners.OrderBy(o => o.Id).Select(o => new OwnerBackup
        {
            Id = o.Id, Name = o.Name, LicenceIssueDate = o.LicenceIssueDate, DriverNumber = o.DriverNumber,
            AddedDate = o.AddedDate, AddedBy = o.AddedBy, ModifiedDate = o.ModifiedDate, ModifiedBy = o.ModifiedBy
        }).ToListAsync(),
        Vehicles = await db.Vehicles.OrderBy(v => v.Id).Select(v => new VehicleBackup
        {
            Id = v.Id, OwnerId = v.OwnerId, Type = v.Type, FuelType = v.FuelType, Make = v.Make, Model = v.Model,
            RegistrationNumber = v.RegistrationNumber, RegistrationDate = v.RegistrationDate, RegistrationTransferredDate = v.RegistrationTransferredDate, PurchasedDate = v.PurchasedDate,
            PurchasePrice = v.PurchasePrice, DisposalMethod = v.DisposalMethod, DisposedDate = v.DisposedDate, DisposalPrice = v.DisposalPrice,
            MotDueDate = v.MotDueDate, TaxDueDate = v.TaxDueDate, ServiceDueDate = v.ServiceDueDate,
            ServiceDueMileage = v.ServiceDueMileage, ServiceIntervalMonths = v.ServiceIntervalMonths, ServiceIntervalMiles = v.ServiceIntervalMiles,
            AddedDate = v.AddedDate, AddedBy = v.AddedBy, ModifiedDate = v.ModifiedDate, ModifiedBy = v.ModifiedBy
        }).ToListAsync(),
        FuelBrands = await db.FuelBrands.OrderBy(b => b.Id).Select(b => new FuelBrandBackup
        {
            Id = b.Id, Name = b.Name,
            AddedDate = b.AddedDate, AddedBy = b.AddedBy, ModifiedDate = b.ModifiedDate, ModifiedBy = b.ModifiedBy
        }).ToListAsync(),
        FuelStations = await db.FuelStations.OrderBy(s => s.Id).Select(s => new FuelStationBackup
        {
            Id = s.Id, FuelBrandId = s.FuelBrandId, Name = s.Name,
            AddedDate = s.AddedDate, AddedBy = s.AddedBy, ModifiedDate = s.ModifiedDate, ModifiedBy = s.ModifiedBy
        }).ToListAsync(),
        FuelEntries = await db.FuelEntries.OrderBy(f => f.Id).Select(f => new FuelEntryBackup
        {
            Id = f.Id, VehicleId = f.VehicleId, Date = f.Date, Litres = f.Litres, CostPerLitre = f.CostPerLitre,
            VoucherPerLitre = f.VoucherPerLitre, PartialFill = f.PartialFill, TripAverageMpg = f.TripAverageMpg, TripMiles = f.TripMiles,
            Range = f.Range, Odometer = f.Odometer, Notes = f.Notes,
            AddedDate = f.AddedDate, AddedBy = f.AddedBy, ModifiedDate = f.ModifiedDate, ModifiedBy = f.ModifiedBy
        }).ToListAsync(),
        FuelEntryStops = await db.FuelEntryStops.OrderBy(s => s.FuelEntryId).ThenBy(s => s.Sequence).Select(s => new FuelEntryStopBackup
        {
            FuelEntryId = s.FuelEntryId, Sequence = s.Sequence, FuelStationId = s.FuelStationId,
            AddedDate = s.AddedDate, AddedBy = s.AddedBy, ModifiedDate = s.ModifiedDate, ModifiedBy = s.ModifiedBy
        }).ToListAsync(),
        ServiceRecords = await db.ServiceRecords.OrderBy(s => s.Id).Select(s => new ServiceRecordBackup
        {
            Id = s.Id, VehicleId = s.VehicleId, Date = s.Date, Mileage = s.Mileage, Garage = s.Garage, GarageLocation = s.GarageLocation, UnderPreviousOwner = s.UnderPreviousOwner, MileageEstimated = s.MileageEstimated,
            AddedDate = s.AddedDate, AddedBy = s.AddedBy, ModifiedDate = s.ModifiedDate, ModifiedBy = s.ModifiedBy
        }).ToListAsync(),
        Expenses = await db.Expenses.OrderBy(x => x.Id).Select(x => new ExpenseBackup
        {
            Id = x.Id, VehicleId = x.VehicleId, Date = x.Date, Supplier = x.Supplier, InvoiceNumber = x.InvoiceNumber,
            Mileage = x.Mileage, MileageEstimated = x.MileageEstimated, Notes = x.Notes, MotTestId = x.MotTestId, ServiceRecordId = x.ServiceRecordId,
            AddedDate = x.AddedDate, AddedBy = x.AddedBy, ModifiedDate = x.ModifiedDate, ModifiedBy = x.ModifiedBy
        }).ToListAsync(),
        ExpenseLines = await db.ExpenseLines.OrderBy(l => l.ExpenseId).ThenBy(l => l.Sequence).Select(l => new ExpenseLineBackup
        {
            ExpenseId = l.ExpenseId, Sequence = l.Sequence, Kind = l.Kind, Category = l.Category, Description = l.Description,
            PartNumber = l.PartNumber, Quantity = l.Quantity, Net = l.Net, Vat = l.Vat, CoversMonths = l.CoversMonths,
            AddedDate = l.AddedDate, AddedBy = l.AddedBy, ModifiedDate = l.ModifiedDate, ModifiedBy = l.ModifiedBy
        }).ToListAsync(),
        VehicleValuations = await db.VehicleValuations.OrderBy(v => v.Id).Select(v => new VehicleValuationBackup
        {
            Id = v.Id, VehicleId = v.VehicleId, Date = v.Date, Mileage = v.Mileage, Value = v.Value, Type = v.Type, Grade = v.Grade, Source = v.Source,
            AddedDate = v.AddedDate, AddedBy = v.AddedBy, ModifiedDate = v.ModifiedDate, ModifiedBy = v.ModifiedBy
        }).ToListAsync(),
        InsurancePolicies = await db.InsurancePolicies.OrderBy(p => p.Id).Select(p => new InsurancePolicyBackup
        {
            Id = p.Id, OwnerId = p.OwnerId, StartDate = p.StartDate, EndDate = p.EndDate, Provider = p.Provider,
            PolicyNumber = p.PolicyNumber, Cover = p.Cover, Premium = p.Premium, Excess = p.Excess,
            NamedDrivers = p.NamedDrivers, NoClaimsYears = p.NoClaimsYears, ProtectedNoClaims = p.ProtectedNoClaims, Notes = p.Notes,
            AddedDate = p.AddedDate, AddedBy = p.AddedBy, ModifiedDate = p.ModifiedDate, ModifiedBy = p.ModifiedBy
        }).ToListAsync(),
        InsurancePolicyVehicles = await db.InsurancePolicyVehicles.OrderBy(v => v.InsurancePolicyId).ThenBy(v => v.From).ThenBy(v => v.Id)
            .Select(v => new InsurancePolicyVehicleBackup
            {
                InsurancePolicyId = v.InsurancePolicyId, VehicleId = v.VehicleId, From = v.From, To = v.To, Adjustment = v.Adjustment,
                AddedDate = v.AddedDate, AddedBy = v.AddedBy, ModifiedDate = v.ModifiedDate, ModifiedBy = v.ModifiedBy
            }).ToListAsync(),
        InsurancePolicyDrivers = await db.InsurancePolicyDrivers.OrderBy(d => d.InsurancePolicyId).ThenBy(d => d.Id)
            .Select(d => new InsurancePolicyDriverBackup
            {
                InsurancePolicyId = d.InsurancePolicyId, OwnerId = d.OwnerId,
                AddedDate = d.AddedDate, AddedBy = d.AddedBy, ModifiedDate = d.ModifiedDate, ModifiedBy = d.ModifiedBy
            }).ToListAsync(),
        Claims = await db.Claims.OrderBy(c => c.Id).Select(c => new ClaimBackup
        {
            Id = c.Id, OwnerId = c.OwnerId, VehicleId = c.VehicleId, InsurancePolicyId = c.InsurancePolicyId, Date = c.Date,
            Type = c.Type, Fault = c.Fault, TotalValue = c.TotalValue,
            AddedDate = c.AddedDate, AddedBy = c.AddedBy, ModifiedDate = c.ModifiedDate, ModifiedBy = c.ModifiedBy
        }).ToListAsync(),
        MotTests = await db.MotTests.OrderBy(t => t.Id).Select(t => new MotTestBackup
        {
            Id = t.Id, VehicleId = t.VehicleId, CompletedDate = t.CompletedDate, Passed = t.Passed, ExpiryDate = t.ExpiryDate,
            Odometer = t.Odometer, OdometerInKilometres = t.OdometerInKilometres, MotTestNumber = t.MotTestNumber,
            RegistrationAtTest = t.RegistrationAtTest, DataSource = t.DataSource,
            AddedDate = t.AddedDate, AddedBy = t.AddedBy, ModifiedDate = t.ModifiedDate, ModifiedBy = t.ModifiedBy
        }).ToListAsync(),
        MotDefects = await db.MotDefects.OrderBy(d => d.MotTestId).ThenBy(d => d.Sequence).Select(d => new MotDefectBackup
        {
            MotTestId = d.MotTestId, Sequence = d.Sequence, Type = d.Type, Text = d.Text, Dangerous = d.Dangerous,
            AddedDate = d.AddedDate, AddedBy = d.AddedBy, ModifiedDate = d.ModifiedDate, ModifiedBy = d.ModifiedBy
        }).ToListAsync()
    };

    /// <summary>
    /// Replaces all the user's data with the backup's, in one transaction: if anything fails,
    /// nothing changes. Rows get new ids; their audit columns are kept from the backup.
    /// </summary>
    public async Task RestoreAsync(BackupFile backup)
    {
        // The retrying execution strategy needs the whole transaction inside it, so it can be replayed as one unit.
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync();

            // The query filters limit these to the current user's rows. Stops go first, as they
            // stop their stations being deleted, and fill-ups before their vehicles. Sent reminders and
            // MOT tests (with their defects), expenses (with their lines), values and insurance policy vehicles go with their vehicles (FK cascade), so restored due dates are reminded about afresh.
            await db.FuelEntryStops.ExecuteDeleteAsync();
            await db.FuelEntries.ExecuteDeleteAsync();
            await db.Expenses.ExecuteDeleteAsync();   // before the services they can link to (their lines cascade)
            await db.ServiceRecords.ExecuteDeleteAsync();
            await db.Claims.ExecuteDeleteAsync();   // they stop their owners being deleted
            await db.Vehicles.ExecuteDeleteAsync();
            await db.InsurancePolicies.ExecuteDeleteAsync();   // so do these
            await db.Owners.ExecuteDeleteAsync();
            await db.FuelStations.ExecuteDeleteAsync();
            await db.FuelBrands.ExecuteDeleteAsync();

            AddRows(backup);
            db.KeepAuditValues = true;
            try { await db.SaveChangesAsync(); }
            finally { db.KeepAuditValues = false; }

            await transaction.CommitAsync();
        });
        db.ChangeTracker.Clear();
    }

    private void AddRows(BackupFile backup)
    {
        var owners = backup.Owners.ToDictionary(o => o.Id, o => Audited(o, new Owner { Name = o.Name, LicenceIssueDate = o.LicenceIssueDate, DriverNumber = o.DriverNumber }));
        var vehicles = backup.Vehicles.ToDictionary(v => v.Id, v => Audited(v, new Vehicle
        {
            Owner = owners[v.OwnerId], Type = v.Type, FuelType = v.FuelType, Make = v.Make, Model = v.Model,
            RegistrationNumber = v.RegistrationNumber, RegistrationDate = v.RegistrationDate, RegistrationTransferredDate = v.RegistrationTransferredDate, PurchasedDate = v.PurchasedDate,
            PurchasePrice = v.PurchasePrice, DisposalMethod = v.DisposalMethod, DisposedDate = v.DisposedDate, DisposalPrice = v.DisposalPrice,
            MotDueDate = v.MotDueDate, TaxDueDate = v.TaxDueDate, ServiceDueDate = v.ServiceDueDate,
            ServiceDueMileage = v.ServiceDueMileage, ServiceIntervalMonths = v.ServiceIntervalMonths, ServiceIntervalMiles = v.ServiceIntervalMiles
        }));
        var brands = backup.FuelBrands.ToDictionary(b => b.Id, b => Audited(b, new FuelBrand { Name = b.Name }));
        var stations = backup.FuelStations.ToDictionary(s => s.Id, s => Audited(s, new FuelStation
        {
            FuelBrand = brands[s.FuelBrandId], Name = s.Name
        }));
        var entries = backup.FuelEntries.ToDictionary(f => f.Id, f => Audited(f, new FuelEntry
        {
            Vehicle = vehicles[f.VehicleId], Date = f.Date, Litres = f.Litres, CostPerLitre = f.CostPerLitre,
            VoucherPerLitre = f.VoucherPerLitre, PartialFill = f.PartialFill, TripAverageMpg = f.TripAverageMpg, TripMiles = f.TripMiles,
            Range = f.Range, Odometer = f.Odometer, Notes = f.Notes
        }));
        var services = backup.ServiceRecords.ToDictionary(s => s.Id, s => Audited(s, new ServiceRecord
        {
            Date = s.Date, Mileage = s.Mileage, Garage = s.Garage, GarageLocation = s.GarageLocation, UnderPreviousOwner = s.UnderPreviousOwner,
            MileageEstimated = s.MileageEstimated
        }));
        foreach (var s in backup.ServiceRecords)
            vehicles[s.VehicleId].ServiceRecords.Add(services[s.Id]);
        var expenses = backup.Expenses.ToDictionary(x => x.Id, x => Audited(x, new Expense
        {
            Date = x.Date, Supplier = x.Supplier, InvoiceNumber = x.InvoiceNumber, Mileage = x.Mileage,
            MileageEstimated = x.MileageEstimated, Notes = x.Notes
        }));
        foreach (var x in backup.Expenses)
            vehicles[x.VehicleId].Expenses.Add(expenses[x.Id]);
        foreach (var l in backup.ExpenseLines)
            expenses[l.ExpenseId].Lines.Add(Audited(l, new ExpenseLine
            {
                Sequence = l.Sequence, Kind = l.Kind, Category = l.Category, Description = l.Description, PartNumber = l.PartNumber,
                Quantity = l.Quantity, Net = l.Net, Vat = l.Vat,
                CoversMonths = l.Category == ExpenseCategory.Tax ? l.CoversMonths ?? 12 : null
            }));
        foreach (var v in backup.VehicleValuations)
            vehicles[v.VehicleId].Valuations.Add(Audited(v, new VehicleValuation
            {
                Date = v.Date, Mileage = v.Mileage, Value = v.Value, Type = v.Type, Grade = v.Grade, Source = v.Source
            }));
        var policies = backup.InsurancePolicies.ToDictionary(p => p.Id, p => Audited(p, new InsurancePolicy
            {
                Owner = owners[p.OwnerId], StartDate = p.StartDate, EndDate = p.EndDate, Provider = p.Provider, PolicyNumber = p.PolicyNumber, Cover = p.Cover,
                Premium = p.Premium, Excess = p.Excess, NamedDrivers = p.NamedDrivers, NoClaimsYears = p.NoClaimsYears,
                ProtectedNoClaims = p.ProtectedNoClaims, Notes = p.Notes
            }));
        foreach (var v in backup.InsurancePolicyVehicles)
            policies[v.InsurancePolicyId].Vehicles.Add(Audited(v, new InsurancePolicyVehicle
            {
                Vehicle = vehicles[v.VehicleId], From = v.From, To = v.To, Adjustment = v.Adjustment
            }));
        foreach (var d in backup.InsurancePolicyDrivers)
            policies[d.InsurancePolicyId].Drivers.Add(Audited(d, new InsurancePolicyDriver { Owner = owners[d.OwnerId] }));
        foreach (var c in backup.Claims)
            owners[c.OwnerId].Claims.Add(Audited(c, new Claim
            {
                Vehicle = vehicles[c.VehicleId], InsurancePolicy = c.InsurancePolicyId is { } policyId ? policies[policyId] : null,
                Date = c.Date, Type = c.Type, Fault = c.Fault, TotalValue = c.TotalValue
            }));
        var motTests = backup.MotTests.ToDictionary(t => t.Id, t => Audited(t, new MotTest
        {
            CompletedDate = t.CompletedDate, Passed = t.Passed, ExpiryDate = t.ExpiryDate, Odometer = t.Odometer,
            OdometerInKilometres = t.OdometerInKilometres, MotTestNumber = t.MotTestNumber,
            RegistrationAtTest = t.RegistrationAtTest, DataSource = t.DataSource
        }));
        foreach (var t in backup.MotTests)
            vehicles[t.VehicleId].MotTests.Add(motTests[t.Id]);
        foreach (var x in backup.Expenses.Where(x => x.MotTestId is not null))
            expenses[x.Id].MotTest = motTests[x.MotTestId!.Value];
        foreach (var x in backup.Expenses.Where(x => x.ServiceRecordId is not null))
            expenses[x.Id].ServiceRecord = services[x.ServiceRecordId!.Value];
        foreach (var d in backup.MotDefects)
            motTests[d.MotTestId].Defects.Add(Audited(d, new MotDefect { Sequence = d.Sequence, Type = d.Type, Text = d.Text, Dangerous = d.Dangerous }));
        foreach (var s in backup.FuelEntryStops)
            entries[s.FuelEntryId].Stops.Add(Audited(s, new FuelEntryStop { Sequence = s.Sequence, FuelStation = stations[s.FuelStationId] }));

        db.AddRange(owners.Values);
        db.AddRange(vehicles.Values);
        db.AddRange(policies.Values);
        db.AddRange(brands.Values);
        db.AddRange(stations.Values);
        db.AddRange(entries.Values);
    }

    private static T Audited<T>(BackupRow row, T entity) where T : AuditedEntity
    {
        entity.AddedDate = row.AddedDate;
        entity.AddedBy = row.AddedBy;
        entity.ModifiedDate = row.ModifiedDate;
        entity.ModifiedBy = row.ModifiedBy;
        return entity;
    }
}
