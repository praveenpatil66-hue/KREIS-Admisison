using System.Text;
using KreisAdmission.Core.Data;
using KreisAdmission.Core.Domain;
using KreisAdmission.Core.Import;
using KreisAdmission.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KreisAdmission.Web.Pages.Admin;

/// <summary>One KEA student and where they stand now.</summary>
public sealed record KeaLine(KeaStudent Student, Allotment? Seat);

public class KeaModel(AdmissionDb db, YearSetting years, CurrentUser me, TimeProvider clock, Text t) : AppPage
{
    public string Year { get; private set; } = "";
    public List<ImportError> Errors { get; private set; } = [];
    public string? Checked { get; private set; }
    [BindProperty(SupportsGet = true)] public string? Q { get; set; }

    public int Total { get; private set; }
    public int Admitted { get; private set; }
    public int Waiting { get; private set; }
    public int WantUpgrade { get; private set; }
    public List<(string Reason, int N)> NoSeat { get; private set; } = [];
    public int NotYetInARound { get; private set; }
    public List<KeaLine> Lines { get; private set; } = [];

    /// <summary>The seat each student holds now (waiting or admitted), by KEA student.</summary>
    private async Task<Dictionary<int, Allotment>> HoldingAsync(IEnumerable<int>? only = null)
    {
        var q = db.Allotments.Include(a => a.Seat).ThenInclude(s => s!.School).Include(a => a.Round)
            .Where(a => a.Year == Year && a.KeaStudentId != null && (a.Status == AllotmentStatus.Allotted || a.Status == AllotmentStatus.Admitted));
        if (only is not null) { var ids = only.ToList(); q = q.Where(a => ids.Contains(a.KeaStudentId!.Value)); }
        return (await q.ToListAsync()).GroupBy(a => a.KeaStudentId!.Value).ToDictionary(g => g.Key, g => g.First());
    }

    private async Task LoadAsync()
    {
        Year = await years.GetAsync();
        Total = await db.KeaStudents.CountAsync(k => k.Year == Year);
        var holding = db.Allotments.Where(a => a.Year == Year && a.KeaStudentId != null);
        Admitted = await holding.CountAsync(a => a.Status == AllotmentStatus.Admitted);
        Waiting = await holding.CountAsync(a => a.Status == AllotmentStatus.Allotted);
        WantUpgrade = await holding.CountAsync(a => a.Status == AllotmentStatus.Admitted && a.WantsUpgrade);
        var withSeat = holding.Where(a => a.Status == AllotmentStatus.Allotted || a.Status == AllotmentStatus.Admitted).Select(a => a.KeaStudentId);
        var without = db.KeaStudents.Where(k => k.Year == Year && !withSeat.Contains(k.Id));
        NoSeat = (await without.Where(k => k.LastReason != null).GroupBy(k => k.LastReason!).Select(g => new { g.Key, N = g.Count() }).ToListAsync())
            .OrderByDescending(x => x.N).Select(x => (x.Key, x.N)).ToList();
        NotYetInARound = await without.CountAsync(k => k.LastReason == null);

        List<KeaStudent> students;
        if (!string.IsNullOrWhiteSpace(Q))
        {
            var q = Q.Trim();
            var upper = q.ToUpperInvariant();
            students = await db.KeaStudents.Where(k => k.Year == Year && (k.ApplicationNo == q || k.Name.Contains(upper) || k.Name.Contains(q)))
                .OrderBy(k => k.Rank).Take(100).ToListAsync();
        }
        else students = await without.OrderBy(k => k.Rank).Take(50).ToListAsync();
        var seats = await HoldingAsync(students.Select(s => s.Id));
        Lines = students.Select(s => new KeaLine(s, seats.GetValueOrDefault(s.Id))).ToList();
    }

    public async Task OnGetAsync() => await LoadAsync();

    public async Task<IActionResult> OnPostAsync(IFormFile? file, string? action)
    {
        await LoadAsync();
        if (file is null || file.Length == 0) { ProblemNow(t["Choose KEA's student list (.xlsx or .csv)."]); return Page(); }
        KeaFile parsed;
        await using (var s = file.OpenReadStream())
        {
            try { parsed = KeaImport.Read(s, file.FileName); }
            catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
            {
                ProblemNow(t["The file could not be read. Use .xlsx or .csv."]); return Page();
            }
        }
        if (parsed.Rows.Count == 0 && parsed.Ok) parsed.Errors.Add(new(0, "The file has no students."));
        if (parsed.Rows.Count > 0) await KeaImport.CheckAgainstDbAsync(db, parsed, Year);
        Errors = parsed.Errors;
        Checked = $"{file.FileName}: {parsed.Rows.Count} students.";
        if (!parsed.Ok || action != "save") return Page();

        var r = await KeaImport.SaveAsync(db, parsed, Year, (await me.ScopeAsync()).UserName, Path.GetFileName(file.FileName), clock.GetUtcNow().UtcDateTime);
        Notice(t.F("KEA list saved: {0} added, {1} updated, {2} unchanged.", r.Added, r.Updated, r.Unchanged) +
               (r.NotInFile > 0 ? " " + t.F("{0} students loaded earlier are not in this file; they were kept.", r.NotInFile) : "") +
               (parsed.RankedByMarks ? " " + t.F("Ranks worked out from marks in each district; {0} children have the same marks as another child in their district.", parsed.Tied) : ""));
        return RedirectToPage();
    }

    /// <summary>Every KEA student with their result so far, for KEA or for SMS to parents.</summary>
    public async Task<IActionResult> OnGetExportAsync()
    {
        Year = await years.GetAsync();
        var students = await db.KeaStudents.Where(k => k.Year == Year).OrderBy(k => k.Rank).ToListAsync();
        var seats = await HoldingAsync();
        var sb = new StringBuilder(Csv.Line("KEA RANK", "APPLICATION NO", "STUDENT NAME", "GENDER", "CATEGORY", "SPECIAL CATEGORY CLAIMED", "DISTRICT", "TALUK",
            "RESULT", "SCHOOL CODE", "SCHOOL NAME", "SCHOOL DISTRICT", "OPTION", "OF OPTIONS", "ROUND", "REASON") + "\n");
        foreach (var k in students)
        {
            var a = seats.GetValueOrDefault(k.Id);
            sb.AppendLine(Csv.Line(k.Rank, k.ApplicationNo, k.Name, k.Gender, k.ReportCategory, k.SpecialClaim, k.District, k.Taluk,
                a is null ? (k.LastReason is null ? "NOT YET IN A ROUND" : "NO SEAT") : a.Status == AllotmentStatus.Admitted ? "ADMITTED" : "ALLOTTED, WAITING",
                a?.Seat!.SchoolCode, a?.Seat!.School!.Name, a?.Seat!.School!.District, a?.OptionNo, k.OptionList.Count, a?.Round!.Name,
                a is null ? t.Reason(k.LastReason) : ""));
        }
        db.Audit.Add(new AuditEntry { At = DateTime.UtcNow, User = (await me.ScopeAsync()).UserName, Action = "ExportedKeaResults", Entity = "KeaStudent", EntityId = Year, Details = $"{students.Count} students" });
        await db.SaveChangesAsync();
        return Csv.File(sb, $"kea-results-{Year}.csv");
    }
}
