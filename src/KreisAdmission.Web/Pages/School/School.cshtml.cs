using KreisAdmission.Core.Data;
using KreisAdmission.Core.Domain;
using KreisAdmission.Core.Services;
using KreisAdmission.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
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

    /// <summary>A date for a dd-mm-yyyy text box: what the user typed if it could not be read, else the stored date.</summary>
    public string DateText(string name, DateOnly? value) =>
        ModelState.TryGetValue(name, out var e) && e.Errors.Count > 0 && e.AttemptedValue is { } typed ? typed : value?.ToString(DateBinder.Format) ?? "";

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
    public Dictionary<int, int> SeatNo { get; private set; } = [];
    public DateOnly Today => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
    [BindProperty(SupportsGet = true)] public string Show { get; set; } = "waiting";

    /// <summary>One square of the seat map: the seat's number in the school and who holds it.</summary>
    public sealed record SeatCell(int No, Seat Seat, Allotment? Holder)
    {
        public string State => Holder is null ? "vacant" : Holder.Status == AllotmentStatus.Admitted ? "admitted" : "waiting";
    }
    public List<SeatCell> Map { get; private set; } = [];
    /// <summary>The open round that closes first: its last date is the principal's deadline.</summary>
    public Round? OpenRound { get; private set; }
    public int DaysLeft => OpenRound is null ? 0 : OpenRound.ClosesOn.DayNumber - Today.DayNumber;
    public Allotment? NextWaiting => Students.Where(a => a.Status == AllotmentStatus.Allotted && a.Round!.IsOpenOn(Today))
        .OrderBy(a => SeatNo.GetValueOrDefault(a.SeatId)).FirstOrDefault();
    public int AdmittedMissingDocs => Students.Count(a => MissingDocs(a) > 0 || (a.Status == AllotmentStatus.Admitted && !HasPhoto(a)));

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await LoadSchoolAsync()) return Scope.IsHeadOffice ? RedirectToPage("/Admin/Students") : NotFound();
        Rounds = await Db.Rounds.Where(r => r.Year == Year).OrderBy(r => r.Number).ToListAsync();
        SeatNo = await SeatNumbers.ForSchoolsAsync(Db, Year, [School.Code]);
        Students = await Db.Allotments.Include(a => a.Seat).Include(a => a.Round).Include(a => a.Files)
            .Where(a => a.Year == Year && a.Seat!.SchoolCode == School.Code)
            .OrderBy(a => a.Status).ThenBy(a => a.Round!.Number).ThenBy(a => a.StudentName)
            .ToListAsync();
        var seats = await Db.Seats.Where(s => s.Year == Year && s.SchoolCode == School.Code).OrderBy(s => s.MatrixNo).ThenBy(s => s.Id).ToListAsync();
        var holders = Students.Where(a => a.HoldsSeat).GroupBy(a => a.SeatId).ToDictionary(g => g.Key, g => g.OrderBy(a => a.Id).First());
        Map = seats.Select((s, i) => new SeatCell(i + 1, s, holders.GetValueOrDefault(s.Id))).ToList();
        // Extra seats (staff children) are counted separately from the school's seats in the seat matrix.
        Seats = seats.Count(s => !s.IsExtra);
        ExtraSeats = seats.Count(s => s.IsExtra);
        OpenRound = Rounds.Where(r => r.IsOpenOn(Today)).OrderBy(r => r.ClosesOn).FirstOrDefault();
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
        "other" => Students.Where(a => a.Status is AllotmentStatus.NotReported or AllotmentStatus.Declined or AllotmentStatus.Left or AllotmentStatus.Upgraded),
        "all" => Students,
        _ => Students.Where(a => a.Status == AllotmentStatus.Allotted),
    };

    public int Count(AllotmentStatus s) => Students.Count(a => a.Status == s);
    public int ExtraSeats { get; private set; }
    public int Vacant => Map.Count(c => !c.Seat.IsExtra && c.Holder is null);
    /// <summary>Documents this student should have that are not uploaded yet (admitted students only).</summary>
    public int MissingDocs(Allotment a) => a.Status != AllotmentStatus.Admitted ? 0
        : StudentFiles.ExpectedDocuments(a.Seat!).Count(k => a.Files.All(f => f.Kind != k));
    public bool HasPhoto(Allotment a) => a.Files.Any(f => f.Kind == FileKind.Photo);
    public bool Overdue(Allotment a) => a.Status == AllotmentStatus.Allotted && !a.Round!.IsOpenOn(Today) && Today > a.Round.OpensOn;
}

public class StudentModel(AdmissionDb db, CurrentUser me, YearSetting years, AdmissionService service, StudentFiles files,
    TimeProvider clock, Text t) : SchoolPage(db, me, years)
{
    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    public Allotment Student { get; private set; } = null!;
    public List<AuditEntry> History { get; private set; } = [];
    public Dictionary<FileKind, StudentFile> Files { get; private set; } = [];
    public List<FileKind> ExpectedFiles { get; private set; } = [];
    public OtpRequest? OpenRequest { get; private set; }
    public bool HasLiveCode { get; private set; }
    public string? OtpSentTo { get; private set; }
    public int SeatsInSchool { get; private set; }
    public int SeatNo { get; private set; }
    public DateOnly Today => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
    public bool RoundOpen => Student.Round!.IsOpenOn(Today);
    public bool CanEdit => Scope.IsHeadOffice || (Scope.IsSchool && RoundOpen);
    public bool CanAdmit => CanEdit && Student.Status is AllotmentStatus.Allotted or AllotmentStatus.NotReported or AllotmentStatus.Declined;
    public bool CanUpload => (Scope.IsSchool || Scope.IsHeadOffice) && Student.Status is AllotmentStatus.Allotted or AllotmentStatus.Admitted;

    /// <summary>The admission form's step shown: the one asked for if already reached, else the next one to fill.</summary>
    [BindProperty(SupportsGet = true)] public int? Step { get; set; }
    public int Steps => AdmissionService.AdmissionSteps;
    public int Reached => Math.Min(Student.DraftStep + 1, Steps);
    public int CurrentStep => Step is { } s && s >= 1 && s <= Reached ? s : Reached;
    public static readonly string[] StepNames = ["Student", "Parents and guardian", "Address", "Certificates", "Photo", "Check and confirm"];
    public int DaysWaiting => Math.Max(0, Today.DayNumber - Student.Round!.OpensOn.DayNumber);
    [BindProperty] public WaitingReason? Waiting { get; set; }
    [BindProperty] public string? WaitingNote { get; set; }

    [BindProperty] public string? SatsId { get; set; }
    [BindProperty] public bool Caste { get; set; }
    [BindProperty] public bool Income { get; set; }
    [BindProperty] public bool Special { get; set; }
    [BindProperty] public string? Mobile { get; set; }
    [BindProperty] public DateOnly? DateOfBirth { get; set; }
    [BindProperty] public string? FatherName { get; set; }
    [BindProperty] public string? MotherName { get; set; }
    [BindProperty] public string? GuardianName { get; set; }
    [BindProperty] public string? GuardianMobile { get; set; }
    [BindProperty] public string? AddressLine { get; set; }
    [BindProperty] public string? Village { get; set; }
    [BindProperty] public string? Taluk { get; set; }
    [BindProperty] public string? AddressDistrict { get; set; }
    [BindProperty] public string? Pin { get; set; }
    [BindProperty] public string? CasteNo { get; set; }
    [BindProperty] public string? IncomeNo { get; set; }
    [BindProperty] public long? AnnualIncome { get; set; }
    [BindProperty] public bool Declaration { get; set; }
    [BindProperty] public bool WantsUpgrade { get; set; }
    [BindProperty] public string? Otp { get; set; }
    [BindProperty] public IFormFile? Photo { get; set; }
    [BindProperty] public string? Note { get; set; }
    [BindProperty] public bool Next { get; set; }

    [BindProperty] public string? Reason { get; set; }
    [BindProperty] public DateOnly? LeftOn { get; set; }
    [BindProperty] public DateOnly? HostelJoinedOn { get; set; }
    [BindProperty] public bool TcReceived { get; set; }
    [BindProperty] public string? TcNumber { get; set; }

    private async Task<bool> LoadAsync()
    {
        if (!await LoadSchoolAsync()) return false;
        var s = await Scope.Allotments(Db.Allotments).Include(a => a.Seat).Include(a => a.Round).Include(a => a.Files)
            .FirstOrDefaultAsync(a => a.Id == Id && a.Seat!.SchoolCode == School.Code);
        if (s is null) return false;
        Student = s;
        Files = s.Files.ToDictionary(f => f.Kind);
        ExpectedFiles = [FileKind.Photo, .. StudentFiles.ExpectedDocuments(s.Seat!)];
        History = await Db.Audit.Where(x => x.Entity == "Allotment" && x.EntityId == s.AllotmentNo && x.SchoolCode == School.Code)
            .OrderByDescending(x => x.At).Take(30).ToListAsync();
        OpenRequest = await Db.OtpRequests.Where(r => r.AllotmentId == s.Id && r.Status != OtpRequestStatus.Cancelled)
            .OrderByDescending(r => r.RequestedAt).FirstOrDefaultAsync();
        var now = clock.GetUtcNow().UtcDateTime;
        HasLiveCode = await Db.AdmissionOtps.AnyAsync(o => o.AllotmentId == s.Id && o.UsedAt == null && o.ExpiresAt > now);
        var numbers = await SeatNumbers.ForSchoolsAsync(Db, s.Year, [School.Code]);
        SeatsInSchool = numbers.Count;
        SeatNo = numbers[s.SeatId];
        return true;
    }

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await LoadAsync()) return NotFound();
        var a = Student;
        SatsId = a.SatsId;
        LeftOn = Today;
        Mobile = Scope.SeesFullMobile ? a.ParentMobile : AreaScope.MaskMobile(a.ParentMobile);
        Caste = a.CasteCertificateChecked; Income = a.IncomeCertificateChecked; Special = a.SpecialCertificateChecked;
        DateOfBirth = a.DateOfBirth; FatherName = a.FatherName; MotherName = a.MotherName;
        GuardianName = a.GuardianName; GuardianMobile = a.GuardianMobile;
        AddressLine = a.AddressLine; Village = a.Village; Taluk = a.Taluk; AddressDistrict = a.AddressDistrict ?? School.District; Pin = a.Pin;
        CasteNo = a.CasteCertificateNo; IncomeNo = a.IncomeCertificateNo; AnnualIncome = a.AnnualIncome;
        HostelJoinedOn = a.HostelJoinedOn; TcReceived = a.TcReceived; TcNumber = a.TcNumber;
        WantsUpgrade = a.WantsUpgrade;
        Waiting = a.WaitingReason; WaitingNote = a.WaitingNote;
        return Page();
    }

    /// <summary>Each step posts only its own fields: the others come from what earlier steps saved.</summary>
    private void FillFromSaved()
    {
        var a = Student;
        var form = Request.HasFormContentType ? Request.Form : null;
        bool Posted(string name) => form?.ContainsKey(name) == true;
        if (!Posted(nameof(SatsId))) SatsId = a.SatsId;
        if (!Posted(nameof(DateOfBirth))) DateOfBirth = a.DateOfBirth;
        if (!Posted(nameof(FatherName))) FatherName = a.FatherName;
        if (!Posted(nameof(MotherName))) MotherName = a.MotherName;
        if (!Posted(nameof(Mobile))) Mobile = a.ParentMobile;
        if (!Posted(nameof(GuardianName))) GuardianName = a.GuardianName;
        if (!Posted(nameof(GuardianMobile))) GuardianMobile = a.GuardianMobile;
        if (!Posted(nameof(AddressLine))) AddressLine = a.AddressLine;
        if (!Posted(nameof(Village))) Village = a.Village;
        if (!Posted(nameof(Taluk))) Taluk = a.Taluk;
        if (!Posted(nameof(AddressDistrict))) AddressDistrict = a.AddressDistrict ?? School.District;
        if (!Posted(nameof(Pin))) Pin = a.Pin;
        if (!Posted(nameof(Caste))) Caste = a.CasteCertificateChecked;
        if (!Posted(nameof(CasteNo))) CasteNo = a.CasteCertificateNo;
        if (!Posted(nameof(Income))) Income = a.IncomeCertificateChecked;
        if (!Posted(nameof(IncomeNo))) IncomeNo = a.IncomeCertificateNo;
        if (!Posted(nameof(AnnualIncome))) AnnualIncome = a.AnnualIncome;
        if (!Posted(nameof(Special))) Special = a.SpecialCertificateChecked;
    }

    private AdmitDetails Details() => new(SatsId ?? "", Today, Caste, Income, Special, Mobile ?? "")
    {
        DateOfBirth = DateOfBirth, FatherName = FatherName, MotherName = MotherName, GuardianName = GuardianName,
        GuardianMobile = GuardianMobile, AddressLine = AddressLine, Village = Village, Taluk = Taluk,
        AddressDistrict = AddressDistrict, Pin = Pin, CasteCertificateNo = CasteNo, IncomeCertificateNo = IncomeNo,
        AnnualIncome = AnnualIncome, Declaration = Declaration, WantsUpgrade = WantsUpgrade, Otp = string.IsNullOrWhiteSpace(Otp) ? null : Otp,
    };

    /// <summary>Saves a photo chosen in the admission form, if any.</summary>
    private async Task SavePhotoAsync()
    {
        if (Photo is { Length: > 0 })
        {
            await using var s = Photo.OpenReadStream();
            await files.SaveAsync(Id, FileKind.Photo, s, Photo.FileName, Scope);
            Files = (await Db.StudentFiles.Where(f => f.AllotmentId == Id).ToListAsync()).ToDictionary(f => f.Kind);
        }
    }

    /// <summary>Runs an action that re-shows this page (keeping what was typed), with a message.</summary>
    private async Task<IActionResult> Stay(Func<Task<string>> action)
    {
        if (!await LoadAsync()) return NotFound();
        FillFromSaved();
        Step = Steps;
        try
        {
            ViewData["Notice"] = await action();
            await LoadAsync();
        }
        catch (AdmissionRuleException ex) { ProblemNow(t.Rule(ex)); }
        Otp = null;
        ModelState.Remove(nameof(Otp));
        return Page();
    }

    private async Task<IActionResult> Do(Func<Task> action, Func<string> done, string? then = null)
    {
        if (!await LoadAsync()) return NotFound();
        try
        {
            await action();
            Notice(done());
            return Redirect(then ?? Link("/School/Index"));
        }
        catch (AdmissionRuleException ex)
        {
            ProblemNow(t.Rule(ex));
            await LoadAsync();
            return Page();
        }
    }

    public Task<IActionResult> OnPostSendOtpAsync() => Stay(async () =>
    {
        await SavePhotoAsync();
        OtpSentTo = await service.SendAdmissionOtpAsync(Id, Details(), Scope);
        return t.F("OTP sent to the parent's mobile {0}. Ask the parent for the 6-digit code and enter it below.", OtpSentTo);
    });

    public Task<IActionResult> OnPostRequestCodeAsync() => Stay(async () =>
    {
        await SavePhotoAsync();
        await service.RequestHeadOfficeCodeAsync(Id, Note, Scope);
        return t["Request sent to head office. When head office gives you the code, enter it in the OTP box."];
    });

    /// <summary>Saves one step of the admission form and opens the next.</summary>
    public async Task<IActionResult> OnPostStepAsync(int step)
    {
        if (!await LoadAsync()) return NotFound();
        FillFromSaved();
        try
        {
            if (step == 5) await SavePhotoAsync();
            await service.SaveStepAsync(Id, step, Details(), Scope);
            return Redirect(Link("/School/Student", new { id = Id, step = step + 1 }) + "#admission");
        }
        catch (AdmissionRuleException ex)
        {
            ProblemNow(t.Rule(ex));
            await LoadAsync();
            Step = step;
            return Page();
        }
    }

    public async Task<IActionResult> OnPostWaitingAsync()
    {
        if (!await LoadAsync()) return NotFound();
        try
        {
            if (Waiting is not { } w) throw new AdmissionRuleException("Choose why the student is still waiting.");
            await service.SetWaitingReasonAsync(Id, w, WaitingNote, Scope);
            Notice(t["Saved. District and head office can see why this student is still waiting."]);
        }
        catch (AdmissionRuleException ex) { Problem(t.Rule(ex)); }
        return Redirect(Link("/School/Student", new { id = Id }));
    }

    public async Task<IActionResult> OnPostAdmitAsync()
    {
        if (!await LoadAsync()) return NotFound();
        FillFromSaved();
        Step = Steps;
        try
        {
            await SavePhotoAsync();
            await service.AdmitAsync(Id, Details(), Scope);
            Notice(t.F("{0} is recorded as admitted.", Student.StudentName));
            if (Next)
            {
                var next = await Db.Allotments.Where(x => x.Year == Year && x.Seat!.SchoolCode == School.Code && x.Status == AllotmentStatus.Allotted && x.Id != Id)
                    .OrderBy(x => x.StudentName).Select(x => (int?)x.Id).FirstOrDefaultAsync();
                if (next is { } n) return Redirect(Link("/School/Student", new { id = n }));
            }
            return Redirect(Link("/School/Student", new { id = Id }));
        }
        catch (AdmissionRuleException ex)
        {
            ProblemNow(t.Rule(ex));
            await LoadAsync();
            Otp = null; ModelState.Remove(nameof(Otp));
            return Page();
        }
    }

    public async Task<IActionResult> OnPostUploadAsync(FileKind kind, IFormFile? file)
    {
        if (!await LoadAsync()) return NotFound();
        if (file is not { Length: > 0 }) { Problem(t["Choose a file to upload."]); return Redirect(Link("/School/Student", new { id = Id })); }
        try
        {
            await using var s = file.OpenReadStream();
            await files.SaveAsync(Id, kind, s, file.FileName, Scope);
            Notice(t.F("{0} uploaded.", T(kind)));
        }
        catch (AdmissionRuleException ex) { Problem(t.Rule(ex)); }
        return Redirect(Link("/School/Student", new { id = Id }) + "#documents");
    }

    private string T(FileKind k) => t.FileKind(k);

    public Task<IActionResult> OnPostFollowUpAsync() =>
        Do(() => service.UpdateFollowUpAsync(Id, new FollowUp(HostelJoinedOn, TcReceived, TcNumber), Scope),
            () => t["Hostel and TC details saved."], Link("/School/Student", new { id = Id }));

    public Task<IActionResult> OnPostNotReportedAsync() =>
        Do(() => service.MarkNotReportedAsync(Id, Reason, Scope), () => t["Recorded: the student did not report. The seat goes back to head office for the next round."]);

    public Task<IActionResult> OnPostDeclinedAsync() =>
        Do(() => service.MarkDeclinedAsync(Id, Reason, Scope), () => t["Recorded: the student declined. The seat goes back to head office for the next round."]);

    public Task<IActionResult> OnPostLeftAsync() =>
        Do(() => service.MarkLeftAsync(Id, LeftOn ?? Today, Reason ?? "", Scope), () => t["Recorded: the student left. The seat is now vacant."]);

    public Task<IActionResult> OnPostResetAsync() =>
        Do(() => service.ResetAsync(Id, Scope), () => t["The student is back to 'waiting'."]);
}

/// <summary>Streams a student's photo or document to the school itself or head office.</summary>
public class FileModel(StudentFiles files, CurrentUser me) : PageModel
{
    public async Task<IActionResult> OnGetAsync(int id, FileKind kind, bool download = false)
    {
        var who = await me.ScopeAsync();
        if (!(who.IsSchool || who.IsHeadOffice)) return NotFound();
        try
        {
            // Photos shown on the student page and slips are not logged each time; documents are.
            var opened = await files.OpenAsync(id, kind, who, log: kind != FileKind.Photo);
            if (opened is not { } f) return NotFound();
            Response.Headers.CacheControl = "no-store";
            return File(f.Content, f.File.ContentType, download ? f.File.FileName : null);
        }
        catch (AdmissionRuleException) { return NotFound(); }
    }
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

public class ReportsModel(AdmissionDb db, CurrentUser me, YearSetting years, TimeProvider clock, Text t)
    : Print.SheetPage(db, me, years, clock, t)
{
    public List<SeatKindRow> Kinds { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await LoadSheetAsync()) return Scope.IsHeadOffice ? RedirectToPage("/Admin/Students") : NotFound();
        Kinds = KreisAdmission.Core.Services.Reports.ByKind(Facts());
        return Page();
    }
}

/// <summary>The principal's view of how their school was allotted: seats by kind, and every child placed here, round by round.</summary>
public class AllotmentModel(AdmissionDb db, CurrentUser me, YearSetting years, AllotmentBySchool report) : SchoolPage(db, me, years)
{
    public SchoolAllotmentDetail Detail { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await LoadSchoolAsync()) return Scope.IsHeadOffice ? RedirectToPage("/Admin/Students") : NotFound();
        Detail = (await report.DetailAsync(Year, Scope, School.Code))!;
        return Page();
    }
}
