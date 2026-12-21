using System.Text;
using KreisAdmission.Core.Data;
using KreisAdmission.Core.Domain;
using KreisAdmission.Core.Services;
using KreisAdmission.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ReportService = KreisAdmission.Core.Services.Reports;

namespace KreisAdmission.Web.Pages.Dashboard;

public class IndexModel(AdmissionDb db, CurrentUser me, YearSetting years, ReportService reports, Text t, TimeProvider clock, AdmissionProgress progress) : AppPage
{
    /// <summary>One school on the district page: its counts, contact and what needs chasing.</summary>
    public sealed record SchoolLine(Tally Tally, KreisAdmission.Core.Domain.School School, int DocsMissing)
    {
        public int WaitingInTime => Tally.Allotted - Tally.Overdue;
    }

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
    public List<SchoolLine> SchoolLines { get; private set; } = [];
    public Round? OpenRound { get; private set; }
    public DateOnly Today => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
    public int DaysLeft => OpenRound is null ? 0 : OpenRound.ClosesOn.DayNumber - Today.DayNumber;
    public int DocsMissing => SchoolLines.Sum(l => l.DocsMissing);
    public int SchoolCount { get; private set; }

    /// <summary>The whole-state page (head office): divisions with their districts.</summary>
    public bool IsState => Level == "Division";
    public Dictionary<string, List<Tally>> DistrictsByDivision { get; private set; } = [];

    /// <summary>Districts head office should follow up first: late ones, then the least filled.</summary>
    public List<Tally> DistrictsToFollow => DistrictsByDivision.Values.SelectMany(d => d)
        .Where(d => d.Overdue > 0 || (OpenRound is not null && d.Allotted > 0))
        .OrderByDescending(d => d.Overdue).ThenBy(d => d.FillPercent).ThenByDescending(d => d.Allotted)
        .Take(6).ToList();

    /// <summary>Schools the officer should phone first: late ones, then those with most students still to record.</summary>
    public List<SchoolLine> ToCall => SchoolLines
        .Where(l => l.Tally.Overdue > 0 || (OpenRound is not null && l.WaitingInTime > 0))
        .OrderByDescending(l => l.Tally.Overdue).ThenByDescending(l => l.WaitingInTime).ThenBy(l => l.School.Code)
        .Take(6).ToList();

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
        OpenRound = Rounds.Where(r => r.IsOpenOn(Today)).OrderBy(r => r.ClosesOn).FirstOrDefault();
        SchoolCount = facts.Select(f => f.SchoolCode).Distinct().Count();
        if (Level == "School") await LoadSchoolLinesAsync();
        await LoadWaitingAsync();
        Daily = await progress.DailyAsync(Year, Scope, District, Division);
        ExceptionCount = (await progress.ExceptionsAsync(Year, Scope, District, Division)).Count;
        UpdatedAt = clock.GetLocalNow().DateTime;
        if (IsState || Level == "District")
            DistrictsByDivision = facts.GroupBy(f => f.Division).ToDictionary(g => g.Key,
                g => ReportService.TallyBy(g, f => f.District, f => f.District, closed).OrderBy(d => d.FillPercent).ThenBy(d => d.Label).ToList());
        return Page();
    }

    public List<DayCount> Daily { get; private set; } = [];
    public int ExceptionCount { get; private set; }
    public DateTime UpdatedAt { get; private set; }
    /// <summary>Students admitted a day, on average over the last three days.</summary>
    public double RecentPace => Daily.Count == 0 ? 0 : Daily.TakeLast(3).Average(d => d.Admitted);
    /// <summary>Days needed at that pace to admit everyone still waiting (null when nobody was admitted lately).</summary>
    public int? DaysNeeded => RecentPace <= 0 ? null : (int)Math.Ceiling(Total.Allotted / RecentPace);

    /// <summary>Students still waiting in this area: how far their admission has got, and the reasons schools gave.</summary>
    public sealed record WaitingView(int Total, int NotStarted, int InProgress, int NoReason, List<(WaitingReason Reason, int Count)> Reasons);
    public WaitingView Waiting { get; private set; } = new(0, 0, 0, 0, []);

    private async Task LoadWaitingAsync()
    {
        var q = Scope.Allotments(db.Allotments).Where(a => a.Year == Year && a.Status == AllotmentStatus.Allotted);
        if (District is not null) q = q.Where(a => a.Seat!.School!.District == District);
        else if (Division is not null) q = q.Where(a => a.Seat!.School!.Division == Division);
        var rows = await q.Select(a => new { a.DraftStep, a.WaitingReason }).ToListAsync();
        Waiting = new WaitingView(rows.Count, rows.Count(r => r.DraftStep == 0), rows.Count(r => r.DraftStep > 0),
            rows.Count(r => r.WaitingReason is null),
            rows.Where(r => r.WaitingReason is not null).GroupBy(r => r.WaitingReason!.Value)
                .Select(g => (g.Key, g.Count())).OrderByDescending(x => x.Item2).ToList());
    }

    private async Task LoadSchoolLinesAsync()
    {
        var codes = Rows.Select(r => int.Parse(r.Key)).ToList();
        var schools = await db.Schools.Where(s => codes.Contains(s.Code)).ToDictionaryAsync(s => s.Code);
        var admitted = await db.Allotments.Include(a => a.Seat).Include(a => a.Files)
            .Where(a => a.Year == Year && a.Status == AllotmentStatus.Admitted && codes.Contains(a.Seat!.SchoolCode))
            .ToListAsync();
        var missing = admitted.GroupBy(a => a.Seat!.SchoolCode).ToDictionary(g => g.Key, g => g.Count(a =>
            StudentFiles.ExpectedDocuments(a.Seat!).Prepend(FileKind.Photo).Any(k => a.Files.All(f => f.Kind != k))));
        SchoolLines = Rows.Where(r => schools.ContainsKey(int.Parse(r.Key)))
            .Select(r => new SchoolLine(r, schools[int.Parse(r.Key)], missing.GetValueOrDefault(int.Parse(r.Key))))
            .OrderBy(l => l.Tally.FillPercent).ThenBy(l => l.School.Code).ToList();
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

    /// <summary>Every district shown on the map, by name (state page: all; division page: that division's).</summary>
    public Dictionary<string, Tally> MapDistricts => DistrictsByDivision.Values.SelectMany(d => d)
        .ToDictionary(d => d.Key, StringComparer.OrdinalIgnoreCase);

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
