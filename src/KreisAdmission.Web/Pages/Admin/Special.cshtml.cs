using KreisAdmission.Core.Data;
using KreisAdmission.Core.Domain;
using KreisAdmission.Core.Import;
using KreisAdmission.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KreisAdmission.Web.Pages.Admin;

/// <summary>One special-category application and the seat it holds now, if any.</summary>
public sealed record SpecialLine(SpecialApplication App, Allotment? Seat);

/// <summary>The register of special-category applications (A–E) that head office imports from the districts.</summary>
public class SpecialModel(AdmissionDb db, YearSetting years, CurrentUser me, TimeProvider clock, Text t) : AppPage
{
    public string Year { get; private set; } = "";
    public List<ImportError> Errors { get; private set; } = [];
    public string? Checked { get; private set; }
    [BindProperty(SupportsGet = true)] public string? Q { get; set; }

    public int Total { get; private set; }
    public int Verified { get; private set; }
    public int WroteExam { get; private set; }
    public int WithSeat { get; private set; }
    public List<(string Group, int N)> ByGroup { get; private set; } = [];
    public List<SpecialLine> Lines { get; private set; } = [];

    private async Task LoadAsync()
    {
        Year = await years.GetAsync();
        var apps = db.SpecialApplications.Where(s => s.Year == Year);
        Total = await apps.CountAsync();
        Verified = await apps.CountAsync(s => s.DocumentsVerified);
        WroteExam = await apps.CountAsync(s => s.KeaApplicationNo != null);
        var claims = await apps.Select(s => s.Claims).ToListAsync();
        ByGroup = Categories.Groups.Select(g => (g, claims.Count(c => Claims.Groups(c).Contains(g)))).ToList();

        var held = await db.Allotments.Include(a => a.Seat).ThenInclude(s => s!.School)
            .Where(a => a.Year == Year && a.SpecialApplicationId != null && (a.Status == AllotmentStatus.Allotted || a.Status == AllotmentStatus.Admitted))
            .ToListAsync();
        var seatOf = held.GroupBy(a => a.SpecialApplicationId!.Value).ToDictionary(g => g.Key, g => g.First());
        WithSeat = seatOf.Count;

        List<SpecialApplication> list;
        if (!string.IsNullOrWhiteSpace(Q))
        {
            var q = Q.Trim();
            var upper = q.ToUpperInvariant();
            list = await apps.Where(s => s.ApplicationNo == q || s.KeaApplicationNo == q || s.Name.Contains(upper) || s.Name.Contains(q) || s.District == upper)
                .OrderBy(s => s.District).ThenBy(s => s.ReceivedAt).Take(200).ToListAsync();
        }
        else list = await apps.OrderBy(s => s.District).ThenBy(s => s.ReceivedAt).Take(50).ToListAsync();
        Lines = list.Select(s => new SpecialLine(s, seatOf.GetValueOrDefault(s.Id))).ToList();
    }

    public async Task OnGetAsync() => await LoadAsync();

    public async Task<IActionResult> OnPostAsync(IFormFile? file, string? action)
    {
        await LoadAsync();
        if (file is null || file.Length == 0) { ProblemNow(t["Choose the special-category register (.xlsx or .csv)."]); return Page(); }
        SpecialFile parsed;
        await using (var s = file.OpenReadStream())
        {
            try { parsed = SpecialImport.Read(s, file.FileName); }
            catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
            {
                ProblemNow(t["The file could not be read. Use .xlsx or .csv."]); return Page();
            }
        }
        if (parsed.Rows.Count == 0 && parsed.Ok) parsed.Errors.Add(new(0, "The file has no applications."));
        if (parsed.Rows.Count > 0) await SpecialImport.CheckAgainstDbAsync(db, parsed, Year);
        Errors = parsed.Errors;
        Checked = $"{file.FileName}: {parsed.Rows.Count} applications.";
        if (!parsed.Ok || action != "save") return Page();

        var r = await SpecialImport.SaveAsync(db, parsed, Year, (await me.ScopeAsync()).UserName, Path.GetFileName(file.FileName), clock.GetUtcNow().UtcDateTime);
        Notice(t.F("Register saved: {0} added, {1} updated, {2} unchanged.", r.Added, r.Updated, r.Unchanged) +
               (r.NotInFile > 0 ? " " + t.F("{0} applications loaded earlier are not in this file; they were kept.", r.NotInFile) : ""));
        return RedirectToPage();
    }
}
