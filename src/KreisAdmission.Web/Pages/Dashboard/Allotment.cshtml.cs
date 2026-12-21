using KreisAdmission.Core.Allotting;
using KreisAdmission.Core.Data;
using KreisAdmission.Core.Domain;
using KreisAdmission.Core.Services;
using KreisAdmission.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KreisAdmission.Web.Pages.Dashboard;

/// <summary>District rounds: the district officer allots the district's remaining students to the district's schools.</summary>
public class AllotmentModel(AdmissionDb db, YearSetting years, CurrentUser me, TimeProvider clock, AllotmentRunner runner, Text t) : AppPage
{
    public string Year { get; private set; } = "";
    /// <summary>The district: the officer's own, or the one head office chose.</summary>
    [BindProperty(SupportsGet = true)] public string? District { get; set; }
    [BindProperty] public bool IncludeNotReported { get; set; }
    [BindProperty] public DateOnly? OpensOn { get; set; }
    [BindProperty] public DateOnly? ClosesOn { get; set; }

    public bool Allowed { get; private set; }
    public bool HandedOver { get; private set; }
    public List<string> Districts { get; private set; } = [];
    public List<(Round Round, int Students, int Admitted, int Waiting)> Rounds { get; private set; } = [];
    public int Residents { get; private set; }
    public int ResidentsWithoutSeat { get; private set; }
    public RunPreview? Preview { get; private set; }
    public DateOnly Today => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);

    private async Task<AreaScope> LoadAsync()
    {
        var who = await me.ScopeAsync();
        Year = await years.GetAsync();
        if (who.Role == Roles.District) District = who.District;
        else if (who.IsHeadOffice) Districts = await db.Schools.Select(s => s.District).Distinct().OrderBy(d => d).ToListAsync();
        Allowed = who.Role == Roles.District || (who.IsHeadOffice && !string.IsNullOrEmpty(District));
        HandedOver = await runner.HandedOverAsync(Year);
        OpensOn ??= Today;
        ClosesOn ??= Today.AddDays(7);
        if (!Allowed) return who;

        var rounds = await db.Rounds.Where(r => r.Year == Year && r.Kind == RoundKind.District && r.District == District).OrderBy(r => r.Number).ToListAsync();
        var ids = rounds.Select(r => r.Id).ToList();
        var counts = await db.Allotments.Where(a => ids.Contains(a.RoundId)).GroupBy(a => new { a.RoundId, a.Status })
            .Select(g => new { g.Key.RoundId, g.Key.Status, N = g.Count() }).ToListAsync();
        Rounds = rounds.Select(r => (r, counts.Where(c => c.RoundId == r.Id).Sum(c => c.N),
            counts.Where(c => c.RoundId == r.Id && c.Status == AllotmentStatus.Admitted).Sum(c => c.N),
            counts.Where(c => c.RoundId == r.Id && c.Status == AllotmentStatus.Allotted).Sum(c => c.N))).ToList();
        var residents = db.KeaStudents.Where(k => k.Year == Year && k.District == District);
        Residents = await residents.CountAsync();
        ResidentsWithoutSeat = await residents.CountAsync(k => !db.Allotments.Any(a => a.KeaStudentId == k.Id &&
            (a.Status == AllotmentStatus.Allotted || a.Status == AllotmentStatus.Admitted)));
        return who;
    }

    private RunRequest Run => new(Year, RoundKind.District, District, IncludeNotReported);

    public async Task OnGetAsync() => await LoadAsync();

    public async Task<IActionResult> OnPostPreviewAsync()
    {
        var who = await LoadAsync();
        if (!Allowed) return Forbid();
        try { Preview = await runner.PreviewAsync(Run, who); }
        catch (AdmissionRuleException ex) { ProblemNow(t.Rule(ex)); }
        return Page();
    }

    public async Task<IActionResult> OnPostConfirmAsync(string? fingerprint)
    {
        var who = await LoadAsync();
        if (!Allowed) return Forbid();
        if (OpensOn is null || ClosesOn is null) { ProblemNow(t["Give an opening date and a closing date on or after it."]); return Page(); }
        try
        {
            var (round, result) = await runner.ConfirmAsync(Run, fingerprint ?? "", null, OpensOn.Value, ClosesOn.Value, who);
            Notice(t.F("{0} confirmed: {1} students allotted. They are now in the schools' logins, who can admit them until {2}.",
                t.Round(round.Name), result.Allotted.Count, round.ClosesOn.ToString("dd-MM-yyyy")));
            return RedirectToPage(new { district = who.IsHeadOffice ? District : null });
        }
        catch (AdmissionRuleException ex) { ProblemNow(t.Rule(ex)); return Page(); }
    }

    public async Task<IActionResult> OnGetPreviewFileAsync(bool includeNotReported)
    {
        var who = await LoadAsync();
        if (!Allowed) return Forbid();
        IncludeNotReported = includeNotReported;
        try { return PreviewCsv.File(await runner.PreviewAsync(Run, who), t, $"district-round-preview-{District}-{Today:yyyy-MM-dd}.csv"); }
        catch (AdmissionRuleException ex) { Problem(t.Rule(ex)); return RedirectToPage(); }
    }
}
