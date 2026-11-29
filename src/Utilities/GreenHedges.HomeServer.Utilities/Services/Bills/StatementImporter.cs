using Microsoft.EntityFrameworkCore;
using GreenHedges.HomeServer.Utilities.Data;
using GreenHedges.HomeServer.Utilities.Models;
using GreenHedges.HomeServer.Utilities.Services.Statements;

namespace GreenHedges.HomeServer.Utilities.Services.Bills;

/// <summary>What happens to an uploaded PDF.</summary>
public enum UploadStatus
{
    /// <summary>Read, adds up, and new: imported.</summary>
    ToImport,

    /// <summary>A statement with the same date and period is already here: left alone.</summary>
    AlreadyIn,

    /// <summary>Another file in the same upload is the same statement: only the first is imported.</summary>
    Duplicate,

    /// <summary>Couldn't be read, or doesn't add up: see its problems.</summary>
    Refused
}

/// <summary>A meter read on a statement, set against the reading here on that date.</summary>
/// <param name="Reading">The reading here on the read's date; null if there's none.</param>
/// <param name="Matches">Whether they agree, to the statement's one decimal place; null with no reading to compare.</param>
public sealed record ReadCheck(UtilityType Utility, MeterRead Read, decimal? Reading, bool? Matches);

/// <summary>What importing one uploaded PDF would do.</summary>
public sealed record UploadPlan(int UploadId, string FileName, StatementReading Reading, UploadStatus Status, List<ReadCheck> ReadChecks)
{
    public StatementContents? Contents => Reading.Statement;
}

/// <summary>
/// Imports statement PDFs: <see cref="UploadAsync"/> keeps them as pending uploads (clearing any left over),
/// <see cref="PreviewAsync"/> reads them and says what importing would do, and <see cref="ImportAsync"/> reads them
/// again and imports the new ones that pass, making the supplier's account if it's the first. The planning is pure
/// (<see cref="Plan"/>).
/// </summary>
public class StatementImporter(AppDbContext db, ILogger<StatementImporter> logger)
{
    /// <summary>
    /// An energy statement prints meter reads to one decimal place, and a water statement in whole m³, so a reading here
    /// within this of one agrees.
    /// </summary>
    public static decimal ReadTolerance(UtilityType utility) => utility == UtilityType.Water ? 0.5m : 0.05m;

    /// <summary>Replaces the user's pending uploads with these.</summary>
    public async Task UploadAsync(IEnumerable<(string FileName, byte[] Pdf)> files)
    {
        await db.StatementUploads.ExecuteDeleteAsync();
        db.StatementUploads.AddRange(files.Select(f => new StatementUpload { FileName = f.FileName, Pdf = f.Pdf }));
        await db.SaveChangesAsync();
    }

    public Task<bool> HasUploadsAsync() => db.StatementUploads.AnyAsync();

    /// <summary>Forgets the pending uploads.</summary>
    public Task CancelAsync() => db.StatementUploads.ExecuteDeleteAsync();

    /// <summary>What importing the pending uploads would do, in the order they were uploaded; empty if there are none.</summary>
    public async Task<List<UploadPlan>> PreviewAsync()
    {
        var uploads = await db.StatementUploads.OrderBy(u => u.Id).Select(u => new { u.Id, u.FileName, u.Pdf }).ToListAsync();
        var readings = uploads.Select(u => (u.Id, u.FileName, StatementReader.Read(u.Pdf))).ToList();

        var existing = (await db.Statements
                .Select(s => new { s.Account!.Supplier, s.StatementDate, s.CoveringFrom, s.CoveringTo })
                .ToListAsync())
            .Select(s => (s.Supplier, s.StatementDate, s.CoveringFrom, s.CoveringTo))
            .ToHashSet();

        var readDates = readings.SelectMany(r => Reads(r.Item3.Statement)).Select(r => r.Read.Date).Distinct().ToList();
        var ours = (await db.Readings
                .Where(r => readDates.Contains(r.Date))
                .Select(r => new { r.Meter!.Utility, r.Date, r.Value })
                .ToListAsync())
            .GroupBy(r => (r.Utility, r.Date))
            .ToDictionary(g => g.Key, g => g.First().Value);

        return Plan(readings, existing, ours);
    }

    /// <summary>
    /// Each upload's status: refused if it can't be imported; already in if its supplier's account has a statement
    /// with its date and period, or a duplicate if an earlier file in the upload is that statement; otherwise to
    /// import. And each actual and initial read on it, set against the reading here that day (estimated reads aren't
    /// readings, so aren't checked). Pure.
    /// </summary>
    public static List<UploadPlan> Plan(
        IEnumerable<(int UploadId, string FileName, StatementReading Reading)> uploads,
        IReadOnlySet<(Supplier, DateOnly StatementDate, DateOnly From, DateOnly To)> existing,
        IReadOnlyDictionary<(UtilityType, DateOnly), decimal> readings)
    {
        var seen = new HashSet<(Supplier, DateOnly, DateOnly, DateOnly)>();
        var plans = new List<UploadPlan>();
        foreach (var (uploadId, fileName, reading) in uploads)
        {
            var contents = reading.Statement;
            var status = UploadStatus.Refused;
            if (reading.CanImport && contents is not null)
            {
                var key = (contents.Supplier, contents.StatementDate, contents.CoveringFrom, contents.CoveringTo);
                status = existing.Contains(key) ? UploadStatus.AlreadyIn
                    : !seen.Add(key) ? UploadStatus.Duplicate
                    : UploadStatus.ToImport;
            }

            var checks = Reads(contents)
                .Where(r => r.Read.Kind != ReadKind.Estimated)
                .Select(r => readings.TryGetValue((r.Utility, r.Read.Date), out var ours)
                    ? new ReadCheck(r.Utility, r.Read, ours, Math.Abs(ours - r.Read.Value) <= ReadTolerance(r.Utility))
                    : new ReadCheck(r.Utility, r.Read, null, null))
                .ToList();
            plans.Add(new UploadPlan(uploadId, fileName, reading, status, checks));
        }
        return plans;
    }

    /// <summary>A statement's meter reads, each once (a line's end read is often the next line's start), by utility then date.</summary>
    private static IEnumerable<(UtilityType Utility, MeterRead Read)> Reads(StatementContents? contents) =>
        contents is null ? [] :
        contents.Charges
            .Where(c => c.Utility is not null)
            .SelectMany(c => new[] { c.StartRead, c.EndRead }.OfType<MeterRead>().Select(r => (Utility: c.Utility!.Value, Read: r)))
            .Distinct()
            .OrderBy(r => r.Utility).ThenBy(r => r.Read.Date);

    /// <summary>
    /// Reads the pending uploads again, imports those to import (making each supplier's account if it's the first) and
    /// forgets the uploads, all or nothing: one transaction, in the retrying execution strategy.
    /// </summary>
    /// <returns>The plans it imported from, or null if there were no pending uploads (already imported, or cancelled).</returns>
    public async Task<List<UploadPlan>?> ImportAsync()
    {
        var plans = await PreviewAsync();
        if (plans.Count == 0) return null;

        var toImport = plans.Where(p => p.Status == UploadStatus.ToImport).ToList();
        if (toImport.Count > 0)
        {
            var pdfs = await db.StatementUploads.Where(u => toImport.Select(p => p.UploadId).Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.Pdf);
            var accounts = await db.Accounts.ToListAsync();
            foreach (var plan in toImport)
            {
                var contents = plan.Contents!;
                var account = accounts.FirstOrDefault(a => a.Supplier == contents.Supplier);
                if (account is null)
                {
                    account = new Account { Supplier = contents.Supplier };
                    accounts.Add(account);
                    db.Accounts.Add(account);
                }
                account.Statements.Add(ToStatement(contents, plan.FileName, pdfs[plan.UploadId]));
            }
        }
        var uploadIds = plans.Select(p => p.UploadId).ToList();
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            // Changes are accepted only once committed, so a retry saves them again.
            await db.SaveChangesAsync(acceptAllChangesOnSuccess: false);
            await db.StatementUploads.Where(u => uploadIds.Contains(u.Id)).ExecuteDeleteAsync();
            await transaction.CommitAsync();
        });
        db.ChangeTracker.AcceptAllChanges();

        // Counts only: never a statement's figures.
        logger.LogInformation("Imported {Imported} statements from {Uploaded} uploaded files", toImport.Count, plans.Count);
        return plans;
    }

    /// <summary>
    /// Reads every imported statement's PDF again and replaces what its header and summary give (its tariffs, its VAT
    /// by rate and its VAT changes), one statement at a time: for statements imported before those were kept, or after
    /// the parser learns more. Never its lines or amounts. A statement whose PDF now reads as a different statement
    /// (another date or period), or can't be read, is left as it is.
    /// </summary>
    /// <returns>How many statements were read again, and how many were left as they are.</returns>
    public async Task<(int Updated, int Skipped)> ReadAgainAsync()
    {
        var statements = await db.Statements.OrderBy(s => s.Id)
            .Select(s => new { s.Id, s.StatementDate, s.CoveringFrom, s.CoveringTo }).ToListAsync();
        var (updated, skipped) = (0, 0);
        foreach (var statement in statements)
        {
            var pdf = await db.Statements.Where(s => s.Id == statement.Id).Select(s => s.Pdf).SingleAsync();
            if (StatementReader.Read(pdf).Statement is not { } contents
                || (contents.StatementDate, contents.CoveringFrom, contents.CoveringTo) != (statement.StatementDate, statement.CoveringFrom, statement.CoveringTo))
            {
                skipped++;
                continue;
            }

            db.StatementTariffs.RemoveRange(await db.StatementTariffs.Where(t => t.StatementId == statement.Id).ToListAsync());
            db.StatementVatRates.RemoveRange(await db.StatementVatRates.Where(v => v.StatementId == statement.Id).ToListAsync());
            db.StatementVatChanges.RemoveRange(await db.StatementVatChanges.Where(v => v.StatementId == statement.Id).ToListAsync());
            var (tariffs, vatRates, vatChanges) = HeaderFacts(contents);
            foreach (var t in tariffs) t.StatementId = statement.Id;
            foreach (var v in vatRates) v.StatementId = statement.Id;
            foreach (var v in vatChanges) v.StatementId = statement.Id;
            db.StatementTariffs.AddRange(tariffs);
            db.StatementVatRates.AddRange(vatRates);
            db.StatementVatChanges.AddRange(vatChanges);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            updated++;
        }

        logger.LogInformation("Read {Updated} statements again; {Skipped} left as they were", updated, skipped);
        return (updated, skipped);
    }

    /// <summary>What a statement's header and summary give, as rows.</summary>
    private static (List<StatementTariffEntry> Tariffs, List<StatementVatRate> VatRates, List<StatementVatChange> VatChanges) HeaderFacts(StatementContents contents) =>
    (
        contents.Tariffs.Select(t => new StatementTariffEntry
        {
            Utility = t.Utility, Name = t.Name.Length > 100 ? t.Name[..100] : t.Name, Ends = t.Ends, ExitFee = t.ExitFee
        }).ToList(),
        contents.Vat.Select(v => new StatementVatRate { Rate = v.Rate, Amount = v.Amount }).ToList(),
        contents.VatChanges.Select(v => new StatementVatChange { Utility = v.Utility, On = v.On, Rate = v.Rate }).ToList()
    );

    private static Statement ToStatement(StatementContents contents, string fileName, byte[] pdf)
    {
        var statement = NewStatement(contents, fileName, pdf);
        (statement.Tariffs, statement.VatRates, statement.VatChanges) = HeaderFacts(contents);
        return statement;
    }

    private static Statement NewStatement(StatementContents contents, string fileName, byte[] pdf) => new()
    {
        StatementDate = contents.StatementDate,
        CoveringFrom = contents.CoveringFrom,
        CoveringTo = contents.CoveringTo,
        Vat = contents.Vat.Sum(v => v.Amount),
        ReturnToSewer = contents.ReturnToSewer,
        FileName = fileName,
        Pdf = pdf,
        Lines = contents.Charges.Select((c, i) => new StatementLine
        {
            Position = i + 1,
            Utility = c.Utility,
            Kind = c.Kind,
            Description = c.Description.Length > 200 ? c.Description[..200] : c.Description,
            From = c.From,
            To = c.To,
            Amount = c.Amount,
            Units = c.Units,
            UnitRate = c.UnitRate,
            Days = c.Days,
            StandingCharge = c.StandingCharge,
            GasUnits = c.GasUnits,
            PrintedCalorificValue = c.PrintedCalorificValue,
            StartRead = c.StartRead?.Value,
            StartReadOn = c.StartRead?.Date,
            StartReadKind = c.StartRead?.Kind,
            EndRead = c.EndRead?.Value,
            EndReadOn = c.EndRead?.Date,
            EndReadKind = c.EndRead?.Kind,
            Service = c.Service
        }).ToList()
    };
}
