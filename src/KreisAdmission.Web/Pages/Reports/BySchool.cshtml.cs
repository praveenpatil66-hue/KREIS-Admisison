using KreisAdmission.Core.Data;
using KreisAdmission.Core.Services;
using KreisAdmission.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KreisAdmission.Web.Pages.Reports;

/// <summary>How each school in the officer's area was allotted, round by round; one school's seats and children on request.</summary>
public class BySchoolModel(CurrentUser me, YearSetting years, AdmissionDb db, AllotmentBySchool report, Text t) : AppPage
{
    [BindProperty(SupportsGet = true)] public string? Division { get; set; }
    [BindProperty(SupportsGet = true)] public string? District { get; set; }
    [BindProperty(SupportsGet = true)] public int? School { get; set; }
    public string Year { get; private set; } = "";
    public List<RoundHeading> Rounds { get; private set; } = [];
    public List<SchoolAllotmentLine> Lines { get; private set; } = [];
    public SchoolAllotmentDetail? Detail { get; private set; }
    public List<string> Divisions { get; private set; } = [];
    public List<string> Districts { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync()
    {
        var scope = await me.ScopeAsync();
        Year = await years.GetAsync();
        if (School is { } code)
        {
            Detail = await report.DetailAsync(Year, scope, code);
            return Detail is null ? NotFound() : Page();
        }
        var schools = scope.Schools(db.Schools);
        Divisions = await schools.Select(s => s.Division).Distinct().OrderBy(x => x).ToListAsync();
        Districts = await schools.Where(s => Division == null || Division == "" || s.Division == Division)
            .Select(s => s.District).Distinct().OrderBy(x => x).ToListAsync();
        (Rounds, Lines) = await report.SummaryAsync(Year, scope, District, Division);
        return Page();
    }

    public async Task<IActionResult> OnGetExcelAsync()
    {
        School = null;
        await OnGetAsync();
        string[] headers = [t["District"], t["Taluk"], t["School code"], t["School"], t["School type"], t["For"], t["Seats"],
            .. Rounds.Select(r => r.Name), t["Held"], t["Admitted"], t["Empty regular"], t["Empty special"], t["Lowest marks on a regular seat"]];
        return Excel.File($"{t["Allotment by school"]} · {Year}", headers,
            Lines.Select(l => new object?[] { l.District, l.Taluk, l.Code, l.Name, l.SchoolCategory, t.SchoolType(l.Type), l.Seats }
                .Concat(Rounds.Select(r => (object?)l.ByRound.GetValueOrDefault(r.Id)))
                .Concat([l.Held, l.Admitted, l.EmptyRegular, l.EmptySpecial, l.LowestRegularMarks]).ToArray()),
            $"allotment-by-school-{Year}.xlsx");
    }
}
