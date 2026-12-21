using KreisAdmission.Core.Allotting;
using KreisAdmission.Core.Services;
using KreisAdmission.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreisAdmission.Web.Pages.Admin;

/// <summary>Head office approves an extra seat for a staff member's child, as an exception.</summary>
public class ExtraModel(YearSetting years, CurrentUser me, TimeProvider clock, ExtraSeats extra, Text t) : AppPage
{
    public string Year { get; private set; } = "";
    public List<ExtraSeatLine> Lines { get; private set; } = [];

    [BindProperty] public int? School { get; set; }
    [BindProperty] public string? Name { get; set; }
    [BindProperty] public string? Gender { get; set; }
    [BindProperty] public string? Category { get; set; }
    [BindProperty] public string? Reason { get; set; }
    [BindProperty] public DateOnly? LastDate { get; set; }
    [BindProperty] public string? ParentMobile { get; set; }

    private async Task LoadAsync()
    {
        Year = await years.GetAsync();
        Lines = await extra.ListAsync(Year, await me.ScopeAsync());
        LastDate ??= DateOnly.FromDateTime(clock.GetLocalNow().DateTime).AddDays(7);
    }

    public async Task OnGetAsync() => await LoadAsync();

    public async Task<IActionResult> OnPostAsync()
    {
        await LoadAsync();
        if (School is null || LastDate is null) { ProblemNow(t["Give the school code and the last date."]); return Page(); }
        try
        {
            var a = await extra.AddStaffChildAsync(Year, new StaffChild(School.Value, Name ?? "", (Gender ?? "").FirstOrDefault(), Category ?? "",
                Reason ?? "", LastDate.Value, ParentMobile), await me.ScopeAsync());
            Notice(t.F("Extra seat approved: {0} is now in school {1}'s login, to be admitted by {2}.", a.StudentName, School.Value, LastDate.Value.ToString("dd-MM-yyyy")));
            return RedirectToPage();
        }
        catch (AdmissionRuleException ex) { ProblemNow(t.Rule(ex)); return Page(); }
    }
}
