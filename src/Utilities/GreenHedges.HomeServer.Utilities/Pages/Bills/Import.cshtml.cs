using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using GreenHedges.HomeServer.Utilities.Services.Bills;

namespace GreenHedges.HomeServer.Utilities.Pages.Bills;

/// <summary>
/// Imports statement PDFs, several at once: uploading keeps them as pending uploads (replacing any left over) and
/// comes back here, which previews them while there are any; importing reads them again, imports those that pass and
/// are new, and forgets them all. Cancelling forgets them.
/// </summary>
[RequestSizeLimit(MaxFiles * MaxBytes)]
[RequestFormLimits(MultipartBodyLengthLimit = MaxFiles * MaxBytes)]
public class ImportModel(StatementImporter importer) : PageModel
{
    /// <summary>A statement is about 200 KB.</summary>
    public const int MaxBytes = 5 * 1024 * 1024;

    /// <summary>Two years of monthly statements is 26 or so.</summary>
    public const int MaxFiles = 60;

    /// <summary>What importing the pending uploads would do; null with none (the upload form instead).</summary>
    public List<UploadPlan>? Plans { get; private set; }

    public async Task OnGetAsync()
    {
        var plans = await importer.PreviewAsync();
        Plans = plans.Count > 0 ? plans : null;
    }

    public async Task<IActionResult> OnPostUploadAsync(List<IFormFile> uploads)
    {
        uploads = uploads.Where(u => u.Length > 0).ToList();
        if (uploads.Count == 0)
            ModelState.AddModelError(string.Empty, "Choose one or more statements (PDFs) to import.");
        else if (uploads.Count > MaxFiles)
            ModelState.AddModelError(string.Empty, $"That's too many files at once: the limit is {MaxFiles}.");
        foreach (var big in uploads.Where(u => u.Length > MaxBytes))
            ModelState.AddModelError(string.Empty, $"{Path.GetFileName(big.FileName)} is too big: the limit is {MaxBytes / 1024 / 1024} MB.");
        if (!ModelState.IsValid) return Page();

        var files = new List<(string, byte[])>();
        foreach (var upload in uploads)
        {
            using var bytes = new MemoryStream();
            await upload.CopyToAsync(bytes);
            files.Add((Path.GetFileName(upload.FileName), bytes.ToArray()));
        }
        await importer.UploadAsync(files);
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostImportAsync()
    {
        if (await importer.ImportAsync() is not { } plans)
        {
            ModelState.AddModelError(string.Empty, "There's nothing waiting to be imported: it's been imported already, or cancelled. Upload the statements again.");
            return Page();
        }

        var imported = plans.Count(p => p.Status == UploadStatus.ToImport);
        var alreadyIn = plans.Count(p => p.Status is UploadStatus.AlreadyIn or UploadStatus.Duplicate);
        var refused = plans.Count(p => p.Status == UploadStatus.Refused);
        TempData["Message"] = $"Imported {BillsFormat.Plural(imported, "statement", "statements")}" +
                              (alreadyIn > 0 ? $"; {alreadyIn} {(alreadyIn == 1 ? "was" : "were")} already here" : "") +
                              (refused > 0 ? $"; {refused} couldn't be imported" : "") + ".";
        return RedirectToPage("Index");
    }

    public async Task<IActionResult> OnPostCancelAsync()
    {
        await importer.CancelAsync();
        return RedirectToPage("Index");
    }
}
