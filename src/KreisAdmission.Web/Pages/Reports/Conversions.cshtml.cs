using KreisAdmission.Core.Data;
using KreisAdmission.Core.Services;
using KreisAdmission.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KreisAdmission.Web.Pages.Reports;

/// <summary>Every converted seat (GO para 10, and special seats converted in earlier years): school, seat, from-tag → to-tag, when and by whom.</summary>
public class ConversionsModel(CurrentUser me, YearSetting years, AdmissionDb db, KreisAdmission.Core.Services.Reports reports, Text t) : AppPage
{
    [BindProperty(SupportsGet = true)] public string? Division { get; set; }
    [BindProperty(SupportsGet = true)] public string? District { get; set; }
    [BindProperty(SupportsGet = true)] public int? School { get; set; }
    public string Year { get; private set; } = "";
    public List<ConversionRow> Rows { get; private set; } = [];
    public List<string> Divisions { get; private set; } = [];
    public List<string> Districts { get; private set; } = [];

    public async Task OnGetAsync()
    {
        var scope = await me.ScopeAsync();
        Year = await years.GetAsync();
        var schools = scope.Schools(db.Schools);
        Divisions = await schools.Select(s => s.Division).Distinct().OrderBy(x => x).ToListAsync();
        Districts = await schools.Where(s => Division == null || Division == "" || s.Division == Division)
            .Select(s => s.District).Distinct().OrderBy(x => x).ToListAsync();
        Rows = await reports.ConversionsAsync(Year, scope, School, District, Division);
    }

    public async Task<IActionResult> OnGetExcelAsync()
    {
        await OnGetAsync();
        return Excel.File($"{t["Converted seats"]} · {Year}",
            [t["Division"], t["District"], t["School code"], t["School"], t["Seat no."], t["From tag"], t["From"], t["To tag"], t["To"], t["Converted on"], t["After round"], t["By"]],
            Rows.Select(r => new object?[] { r.Division, r.District, r.SchoolCode, r.SchoolName, r.SeatNo, r.From.ToString(), t.SeatMeaning(r.From),
                r.To.ToString(), t.SeatMeaning(r.To), r.ConvertedAt, r.AfterRound, r.ConvertedBy }),
            $"converted-seats-{Year}.xlsx");
    }
}
