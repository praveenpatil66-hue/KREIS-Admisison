using KreisAdmission.Core.Data;
using KreisAdmission.Core.Domain;
using KreisAdmission.Core.Services;
using KreisAdmission.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KreisAdmission.Web.Pages.School;

/// <summary>Shared by the school pages: a school user sees its own school; head office passes ?code=.</summary>
public abstract class SchoolPage(AdmissionDb db, CurrentUser me, YearSetting years) : AppPage
{
    protected AdmissionDb Db => db;
    protected CurrentUser Me => me;
    public KreisAdmission.Core.Domain.School School { get; private set; } = null!;
    public AreaScope Scope { get; private set; } = null!;
    public string Year { get; private set; } = "";
    [BindProperty(SupportsGet = true)] public int? Code { get; set; }

    protected async Task<bool> LoadSchoolAsync()
    {
        Scope = await me.ScopeAsync();
        Year = await years.GetAsync();
        var code = Scope.IsSchool ? Scope.SchoolCode : Code;
        if (code is null) return false;
        var school = await Scope.Schools(db.Schools).FirstOrDefaultAsync(s => s.Code == code);
        if (school is null) return false;
        School = school;
        Code = Scope.IsHeadOffice ? school.Code : null; // keep ?code= in links only for head office
        return true;
    }

    public string Link(string page, object? extra = null) =>
        Url.Page(page, extra is null ? new { code = Code } : MergeCode(extra))!;

    private object MergeCode(object extra)
    {
        var d = new RouteValueDictionary(extra);
        if (Code is not null) d["code"] = Code;
        return d;
    }
}

public class IndexModel(AdmissionDb db, CurrentUser me, YearSetting years, TimeProvider clock) : SchoolPage(db, me, years)
{
    public List<Allotment> Students { get; private set; } = [];
    public List<Round> Rounds { get; private set; } = [];
    public int Seats { get; private set; }
    public DateOnly Today => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
    [BindProperty(SupportsGet = true)] public string Show { get; set; } = "waiting";

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await LoadSchoolAsync()) return Scope.IsHeadOffice ? RedirectToPage("/Admin/Students") : NotFound();
        Rounds = await Db.Rounds.Where(r => r.Year == Year).OrderBy(r => r.Number).ToListAsync();
        Seats = await Db.Seats.CountAsync(s => s.Year == Year && s.SchoolCode == School.Code);
        Students = await Db.Allotments.Include(a => a.Seat).Include(a => a.Round)
            .Where(a => a.Year == Year && a.Seat!.SchoolCode == School.Code)
            .OrderBy(a => a.Status).ThenBy(a => a.Round!.Number).ThenBy(a => a.StudentName)
            .ToListAsync();
        if (!Scope.IsSchool)
        {
            Db.Audit.Add(new AuditEntry { At = DateTime.UtcNow, User = Scope.UserName, Action = "ViewedStudents", Entity = "School", EntityId = School.Code.ToString(), SchoolCode = School.Code });
            await Db.SaveChangesAsync();
        }
        return Page();
    }

    public IEnumerable<Allotment> Shown => Show switch
    {
        "admitted" => Students.Where(a => a.Status == AllotmentStatus.Admitted),
        "other" => Students.Where(a => a.Status is AllotmentStatus.NotReported or AllotmentStatus.Declined or AllotmentStatus.Left),
        "all" => Students,
        _ => Students.Where(a => a.Status == AllotmentStatus.Allotted),
    };

    public int Count(AllotmentStatus s) => Students.Count(a => a.Status == s);
    public int Vacant => Seats - Students.Count(a => a.HoldsSeat);
    public bool Overdue(Allotment a) => a.Status == AllotmentStatus.Allotted && !a.Round!.IsOpenOn(Today) && Today > a.Round.OpensOn;
}

public class StudentModel(AdmissionDb db, CurrentUser me, YearSetting years, AdmissionService service, TimeProvider clock, Text t)
    : SchoolPage(db, me, years)
{
    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    public Allotment Student { get; private set; } = null!;
    public List<AuditEntry> History { get; private set; } = [];
    public DateOnly Today => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
    public bool RoundOpen => Student.Round!.IsOpenOn(Today);
    public bool CanEdit => Scope.IsHeadOffice || (Scope.IsSchool && RoundOpen);

    [BindProperty] public string? SatsId { get; set; }
    [BindProperty] public DateOnly? AdmittedOn { get; set; }
    [BindProperty] public bool Caste { get; set; }
    [BindProperty] public bool Income { get; set; }
    [BindProperty] public bool Special { get; set; }
    [BindProperty] public string? Mobile { get; set; }
    [BindProperty] public string? Reason { get; set; }
    [BindProperty] public DateOnly? LeftOn { get; set; }

    private async Task<bool> LoadAsync()
    {
        if (!await LoadSchoolAsync()) return false;
        var s = await Scope.Allotments(Db.Allotments).Include(a => a.Seat).Include(a => a.Round)
            .FirstOrDefaultAsync(a => a.Id == Id && a.Seat!.SchoolCode == School.Code);
        if (s is null) return false;
        Student = s;
        History = await Db.Audit.Where(x => x.Entity == "Allotment" && x.EntityId == s.AllotmentNo && x.SchoolCode == School.Code)
            .OrderByDescending(x => x.At).Take(20).ToListAsync();
        return true;
    }

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await LoadAsync()) return NotFound();
        SatsId = Student.SatsId;
        AdmittedOn = Student.AdmittedOn ?? Today;
        Mobile = Scope.SeesFullMobile ? Student.ParentMobile : AreaScope.MaskMobile(Student.ParentMobile);
        Caste = Student.CasteCertificateChecked; Income = Student.IncomeCertificateChecked; Special = Student.SpecialCertificateChecked;
        LeftOn = Today;
        return Page();
    }

    private async Task<IActionResult> Do(Func<Task> action, Func<string> done)
    {
        if (!await LoadAsync()) return NotFound();
        try
        {
            await action();
            Notice(done());
            return Redirect(Link("/School/Index"));
        }
        catch (AdmissionRuleException ex)
        {
            ProblemNow(t[ex.Message]);
            return Page();
        }
    }

    public Task<IActionResult> OnPostAdmitAsync() => Do(() => service.AdmitAsync(Id,
            new AdmitDetails(SatsId ?? "", AdmittedOn ?? Today, Caste, Income, Special, Mobile ?? ""), Scope),
        () => t.F("{0} is recorded as admitted.", Student.StudentName));

    public Task<IActionResult> OnPostNotReportedAsync() =>
        Do(() => service.MarkNotReportedAsync(Id, Reason, Scope), () => t["Recorded: the student did not report. The seat goes back to head office for the next round."]);

    public Task<IActionResult> OnPostDeclinedAsync() =>
        Do(() => service.MarkDeclinedAsync(Id, Reason, Scope), () => t["Recorded: the student declined. The seat goes back to head office for the next round."]);

    public Task<IActionResult> OnPostLeftAsync() =>
        Do(() => service.MarkLeftAsync(Id, LeftOn ?? Today, Reason ?? "", Scope), () => t["Recorded: the student left. The seat is now vacant."]);

    public Task<IActionResult> OnPostResetAsync() =>
        Do(() => service.ResetAsync(Id, Scope), () => t["The student is back to 'waiting'."]);
}

public class SeatsModel(AdmissionDb db, CurrentUser me, YearSetting years) : SchoolPage(db, me, years)
{
    public List<(Seat Seat, Allotment? Holder)> Rows { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await LoadSchoolAsync()) return Scope.IsHeadOffice ? RedirectToPage("/Admin/Students") : NotFound();
        var seats = await Db.Seats.Where(s => s.Year == Year && s.SchoolCode == School.Code)
            .Include(s => s.Allotments).OrderBy(s => s.MatrixNo).ToListAsync();
        Rows = seats.Select(s => (s, s.Allotments.FirstOrDefault(a => a.HoldsSeat))).ToList();
        return Page();
    }
}
