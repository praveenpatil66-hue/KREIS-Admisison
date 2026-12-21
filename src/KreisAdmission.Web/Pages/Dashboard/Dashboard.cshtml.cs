using System.Text;
using KreisAdmission.Core.Data;
using KreisAdmission.Core.Domain;
using KreisAdmission.Core.Services;
using KreisAdmission.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ReportService = KreisAdmission.Core.Services.Reports;

namespace KreisAdmission.Web.Pages.Dashboard;

public class IndexModel(AdmissionDb db, CurrentUser me, YearSetting years, ReportService reports, Text t) : AppPage
{
    [BindProperty(SupportsGet = true)] public string? Division { get; set; }
    [BindProperty(SupportsGet = true)] public string? District { get; set; }

    public string Year { get; private set; } = "";
    public AreaScope Scope { get; private set; } = null!;
    public string Level { get; private set; } = "Division";
    public string AreaName { get; private set; } = "";
    public Tally Total { get; private set; } = new();
    public List<Tally> Rows { get; private set; } = [];
    public Dictionary<(string, string), Tally> Grid { get; private set; } = [];
    public List<Round> Rounds { get; private set; } = [];
    public List<(KreisAdmission.Core.Domain.School School, int Waiting)> OverdueSchools { get; private set; } = [];
    public int ConvertedSeats { get; private set; }

    private async Task<List<SeatFact>> LoadAsync()
    {
        Scope = await me.ScopeAsync();
        Year = await years.GetAsync();
        // Officers are held to their own area whatever the address says.
        if (Scope.Role == Roles.Division) { Division = Scope.Division; }
        if (Scope.Role == Roles.District) { District = Scope.District; Division = null; }

        var facts = await reports.FactsAsync(Year, Scope);
        if (District is not null) facts = facts.Where(f => f.District == District).ToList();
        else if (Division is not null) facts = facts.Where(f => f.Division == Division).ToList();
        Level = District is not null ? "School" : Division is not null ? "District" : "Division";
        AreaName = District is not null ? $"{District} {t["district"]}" : Division is not null ? $"{Division} {t["division"]}" : t["Karnataka (all schools)"];
        return facts;
    }

    public async Task<IActionResult> OnGetAsync()
    {
        var facts = await LoadAsync();
        var closed = await reports.ClosedRoundIdsAsync(Year);
        Total = ReportService.Total(facts, closed);
        Rows = Level switch
        {
            "School" => ReportService.TallyBy(facts, f => f.SchoolCode.ToString(), f => $"{f.SchoolCode} {f.SchoolName}", closed),
            "District" => ReportService.TallyBy(facts, f => f.District, f => f.District, closed),
            _ => ReportService.TallyBy(facts, f => f.Division, f => f.Division, closed),
        };
        Grid = ReportService.CategoryByGroup(facts, closed);
        ConvertedSeats = facts.Count(f => f.Converted);
        Rounds = await db.Rounds.Where(r => r.Year == Year).OrderBy(r => r.Number).ToListAsync();

        var overdueBySchool = facts.Where(f => f.State == SeatState.Allotted && f.RoundId is { } r && closed.Contains(r))
            .GroupBy(f => f.SchoolCode).ToDictionary(g => g.Key, g => g.Count());
        var schools = await db.Schools.Where(s => overdueBySchool.Keys.Contains(s.Code)).ToListAsync();
        OverdueSchools = schools.Select(s => (s, overdueBySchool[s.Code])).OrderByDescending(x => x.Item2).ToList();
        return Page();
    }

    public async Task<IActionResult> OnGetCsvAsync()
    {
        await OnGetAsync();
        var sb = new StringBuilder();
        sb.AppendLine($"{Level},Seats,Admitted,Waiting,Waiting after round closed,Vacant,Did not join,Left,Filled %");
        foreach (var r in Rows.Append(Total))
            sb.AppendLine($"\"{r.Label.Replace("\"", "\"\"")}\",{r.Seats},{r.Admitted},{r.Allotted},{r.Overdue},{r.Vacant},{r.NotJoined},{r.Left},{r.FillPercent}");
        var name = $"class6-admissions-{Year}-{(District ?? Division ?? "state").Replace(' ', '-').ToLowerInvariant()}.csv";
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv", name);
    }

    public string RowLink(Tally r) => Level switch
    {
        "School" => Url.Page("/Dashboard/School", new { code = r.Key })!,
        "District" => Url.Page("/Dashboard/Index", new { district = r.Key })!,
        _ => Url.Page("/Dashboard/Index", new { division = r.Key })!,
    };
}

public class SchoolModel(AdmissionDb db, CurrentUser me, YearSetting years, ReportService reports) : AppPage
{
    [BindProperty(SupportsGet = true)] public int Code { get; set; }
    public KreisAdmission.Core.Domain.School School { get; private set; } = null!;
    public AreaScope Scope { get; private set; } = null!;
    public string Year { get; private set; } = "";
    public Tally Total { get; private set; } = new();
    public List<Allotment> Students { get; private set; } = [];
    public List<AppUser> Logins { get; private set; } = [];
    public int DocumentsMissing { get; private set; }
    public Dictionary<int, int> SeatNo { get; private set; } = [];

    /// <summary>Photo and documents this student should have but the school has not uploaded.</summary>
    public IEnumerable<FileKind> Missing(Allotment a) =>
        StudentFiles.ExpectedDocuments(a.Seat!).Prepend(FileKind.Photo).Where(k => a.Files.All(f => f.Kind != k));

    public async Task<IActionResult> OnGetAsync()
    {
        Scope = await me.ScopeAsync();
        Year = await years.GetAsync();
        var school = await Scope.Schools(db.Schools).FirstOrDefaultAsync(s => s.Code == Code);
        if (school is null) return NotFound();
        School = school;
        var facts = (await reports.FactsAsync(Year, Scope)).Where(f => f.SchoolCode == Code).ToList();
        Total = ReportService.Total(facts, await reports.ClosedRoundIdsAsync(Year));
        Students = await db.Allotments.Include(a => a.Seat).Include(a => a.Round).Include(a => a.Files)
            .Where(a => a.Year == Year && a.Seat!.SchoolCode == Code)
            .OrderBy(a => a.Status).ThenBy(a => a.StudentName).ToListAsync();
        Logins = await db.Users.Where(u => u.SchoolCode == Code).ToListAsync();
        SeatNo = await SeatNumbers.ForSchoolsAsync(db, Year, [Code]);
        DocumentsMissing = Students.Where(a => a.Status == AllotmentStatus.Admitted).Sum(a => Missing(a).Count());
        db.Audit.Add(new AuditEntry { At = DateTime.UtcNow, User = Scope.UserName, Action = "ViewedStudents", Entity = "School", EntityId = Code.ToString(), SchoolCode = Code });
        await db.SaveChangesAsync();
        return Page();
    }
}
