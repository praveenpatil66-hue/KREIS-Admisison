using System.Text;
using KreisAdmission.Core.Allotting;
using KreisAdmission.Core.Data;
using KreisAdmission.Core.Domain;
using KreisAdmission.Core.Import;
using KreisAdmission.Core.Services;
using KreisAdmission.Web.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KreisAdmission.Web.Pages.Admin;

internal static class Csv
{
    public static string Cell(object? v)
    {
        var s = v?.ToString() ?? "";
        // Stop spreadsheet programs treating a cell as a formula.
        if (s.Length > 0 && "=+-@".Contains(s[0])) s = "'" + s;
        return s.Contains(',') || s.Contains('"') || s.Contains('\n') ? $"\"{s.Replace("\"", "\"\"")}\"" : s;
    }

    public static string Line(params object?[] cells) => string.Join(",", cells.Select(Cell));

    public static FileContentResult File(StringBuilder sb, string name) =>
        new(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv") { FileDownloadName = name };
}

public class IndexModel(AdmissionDb db, YearSetting years) : AppPage
{
    public string Year { get; private set; } = "";
    public int Schools { get; private set; }
    public int SchoolsWithSeats { get; private set; }
    public int Seats { get; private set; }
    public int Rounds { get; private set; }
    public int Students { get; private set; }
    public int SchoolsWithoutLogin { get; private set; }
    public List<string> YearsWithSeats { get; private set; } = [];
    public int OpenOtpRequests { get; private set; }
    [BindProperty] public string? NewYear { get; set; }

    public async Task OnGetAsync()
    {
        Year = await years.GetAsync();
        Schools = await db.Schools.CountAsync();
        SchoolsWithSeats = await db.Seats.Where(s => s.Year == Year).Select(s => s.SchoolCode).Distinct().CountAsync();
        Seats = await db.Seats.CountAsync(s => s.Year == Year);
        Rounds = await db.Rounds.CountAsync(r => r.Year == Year);
        Students = await db.Allotments.CountAsync(a => a.Year == Year);
        SchoolsWithoutLogin = await db.Schools.CountAsync(s => !db.Users.Any(u => u.SchoolCode == s.Code));
        YearsWithSeats = await db.Seats.Select(s => s.Year).Distinct().OrderBy(y => y).ToListAsync();
        OpenOtpRequests = await db.OtpRequests.CountAsync(r => r.Status == OtpRequestStatus.Open);
    }

    public async Task<IActionResult> OnPostYearAsync([FromServices] CurrentUser me)
    {
        if (!YearSetting.IsValid(NewYear)) { Problem("Write the year like 2027-28."); return RedirectToPage(); }
        await years.SetAsync(NewYear!);
        db.Audit.Add(new AuditEntry { At = DateTime.UtcNow, User = (await me.ScopeAsync()).UserName, Action = "YearChanged", Entity = "Setting", EntityId = NewYear });
        await db.SaveChangesAsync();
        Notice($"Now working on {NewYear}.");
        return RedirectToPage();
    }
}

public class SeatMatrixModel(AdmissionDb db, YearSetting years, CurrentUser me) : AppPage
{
    public string Year { get; private set; } = "";
    public List<ImportError> Errors { get; private set; } = [];
    public string? Checked { get; private set; }

    public async Task OnGetAsync() => Year = await years.GetAsync();

    public async Task<IActionResult> OnPostAsync(IFormFile? file, string? action)
    {
        Year = await years.GetAsync();
        if (file is null || file.Length == 0) { ProblemNow("Choose the seat matrix Excel file (.xlsx)."); return Page(); }
        if (!file.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)) { ProblemNow("The seat matrix must be an .xlsx file. Open an .xls file in Excel and save it as .xlsx."); return Page(); }
        SeatMatrixFile parsed;
        await using (var s = file.OpenReadStream())
        {
            try { parsed = SeatMatrixImport.Read(s, Year); }
            catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
            {
                ProblemNow("The file could not be read as an Excel workbook."); return Page();
            }
        }
        Errors = parsed.Errors;
        Checked = $"{file.FileName}: {parsed.Schools.Count} schools, {parsed.Seats.Count} seats " +
                  $"({parsed.Seats.Count(x => x.Group == SeatCode.Regular)} regular, {parsed.Seats.Count(x => x.Group != SeatCode.Regular)} special).";
        if (!parsed.Ok || action != "save") return Page();

        var result = await SeatMatrixImport.SaveAsync(db, parsed, Year, (await me.ScopeAsync()).UserName);
        Notice($"Saved {result.SeatsSaved} seats for {Year}. {result.SchoolsAdded} new schools added." +
               (result.SchoolsSkipped.Count > 0 ? $" {result.SchoolsSkipped.Count} schools kept their existing seats because students are already allotted there: {string.Join(", ", result.SchoolsSkipped.Take(30))}." : ""));
        return RedirectToPage("/Admin/Index");
    }
}

public class RoundsModel(AdmissionDb db, YearSetting years, CurrentUser me, TimeProvider clock, AllotmentRunner runner, Text t) : AppPage
{
    public string Year { get; private set; } = "";
    public List<(Round Round, int Students, int Admitted, int Waiting)> List { get; private set; } = [];
    public DateOnly Today => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
    public bool HandedOver { get; private set; }
    public int KeaStudents { get; private set; }
    public RunPreview? Preview { get; private set; }

    [BindProperty] public string? RoundName { get; set; }
    [BindProperty] public DateOnly? OpensOn { get; set; }
    [BindProperty] public DateOnly? ClosesOn { get; set; }

    private async Task LoadAsync()
    {
        Year = await years.GetAsync();
        var rounds = await db.Rounds.Where(r => r.Year == Year).OrderBy(r => r.Number).ToListAsync();
        var counts = await db.Allotments.Where(a => a.Year == Year).GroupBy(a => new { a.RoundId, a.Status })
            .Select(g => new { g.Key.RoundId, g.Key.Status, N = g.Count() }).ToListAsync();
        List = rounds.Select(r => (r,
            counts.Where(c => c.RoundId == r.Id).Sum(c => c.N),
            counts.Where(c => c.RoundId == r.Id && c.Status == AllotmentStatus.Admitted).Sum(c => c.N),
            counts.Where(c => c.RoundId == r.Id && c.Status == AllotmentStatus.Allotted).Sum(c => c.N))).ToList();
        HandedOver = await runner.HandedOverAsync(Year);
        KeaStudents = await db.KeaStudents.CountAsync(k => k.Year == Year);
        OpensOn ??= Today;
        ClosesOn ??= Today.AddDays(7);
    }

    public async Task OnGetAsync() => await LoadAsync();

    private RunRequest Run => new(Year, RoundKind.State);

    public async Task<IActionResult> OnPostPreviewAsync()
    {
        await LoadAsync();
        try { Preview = await runner.PreviewAsync(Run, await me.ScopeAsync()); }
        catch (AdmissionRuleException ex) { ProblemNow(t.Rule(ex)); }
        return Page();
    }

    public async Task<IActionResult> OnPostConfirmAsync(string? fingerprint)
    {
        await LoadAsync();
        if (OpensOn is null || ClosesOn is null) { ProblemNow(t["Give an opening date and a closing date on or after it."]); return Page(); }
        try
        {
            var (round, result) = await runner.ConfirmAsync(Run, fingerprint ?? "", RoundName, OpensOn.Value, ClosesOn.Value, await me.ScopeAsync());
            Notice(t.F("{0} confirmed: {1} students allotted. They are now in the schools' logins, who can admit them until {2}.",
                t.Round(round.Name), result.Allotted.Count, round.ClosesOn.ToString("dd-MM-yyyy")));
            return RedirectToPage();
        }
        catch (AdmissionRuleException ex) { ProblemNow(t.Rule(ex)); return Page(); }
    }

    /// <summary>The preview as a spreadsheet, made again from the current seats.</summary>
    public async Task<IActionResult> OnGetPreviewFileAsync()
    {
        Year = await years.GetAsync();
        try { return PreviewCsv.File(await runner.PreviewAsync(Run, await me.ScopeAsync()), t, $"state-round-preview-{Year}-{Today:yyyy-MM-dd}.csv"); }
        catch (AdmissionRuleException ex) { Problem(t.Rule(ex)); return RedirectToPage(); }
    }

    public async Task<IActionResult> OnPostHandOverAsync(bool sure)
    {
        Year = await years.GetAsync();
        if (!sure) { Problem(t["Tick the box to confirm that the state rounds are over."]); return RedirectToPage(); }
        await runner.HandOverAsync(Year, await me.ScopeAsync());
        Notice(t["Handed over: district officers can now run district rounds."]);
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDatesAsync(int id, DateOnly opensOn, DateOnly closesOn, bool closed)
    {
        var r = await db.Rounds.FindAsync(id);
        if (r is null) return NotFound();
        if (closesOn < opensOn) { Problem("The closing date is before the opening date."); return RedirectToPage(); }
        var before = $"{r.OpensOn:yyyy-MM-dd}–{r.ClosesOn:yyyy-MM-dd}{(r.ClosedByHeadOffice ? " closed" : "")}";
        r.OpensOn = opensOn; r.ClosesOn = closesOn; r.ClosedByHeadOffice = closed;
        db.Audit.Add(new AuditEntry { At = DateTime.UtcNow, User = (await me.ScopeAsync()).UserName, Action = "RoundChanged", Entity = "Round", EntityId = $"{r.Year} #{r.Number}",
            Details = $"{before} → {opensOn:yyyy-MM-dd}–{closesOn:yyyy-MM-dd}{(closed ? " closed" : "")}" });
        await db.SaveChangesAsync();
        Notice(t.F("{0} updated.", t.Round(r.Name)));
        return RedirectToPage();
    }
}

/// <summary>
/// GO 27-04-2026: after the district rounds, head office places special children still without a seat on vacant special
/// seats of other districts in the same revenue division, nearest district first. Preview, then confirm.
/// </summary>
public class DivisionModel(AdmissionDb db, YearSetting years, CurrentUser me, TimeProvider clock, AllotmentRunner runner, Text t) : AppPage
{
    public string Year { get; private set; } = "";
    public bool HandedOver { get; private set; }
    public List<Round> Rounds { get; private set; } = [];
    public RunPreview? Preview { get; private set; }
    public DateOnly Today => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);

    [BindProperty(SupportsGet = true)] public string? Division { get; set; }
    [BindProperty] public string? RoundName { get; set; }
    [BindProperty] public DateOnly? OpensOn { get; set; }
    [BindProperty] public DateOnly? ClosesOn { get; set; }

    private async Task LoadAsync()
    {
        Year = await years.GetAsync();
        Division = Divisions.Find(Division);
        HandedOver = await runner.HandedOverAsync(Year);
        Rounds = await db.Rounds.Where(r => r.Year == Year && r.Kind == RoundKind.Division).OrderBy(r => r.Number).ToListAsync();
        OpensOn ??= Today;
        ClosesOn ??= Today.AddDays(7);
    }

    private RunRequest Run => new(Year, RoundKind.Division, Division);

    public async Task OnGetAsync() => await LoadAsync();

    public async Task<IActionResult> OnPostPreviewAsync()
    {
        await LoadAsync();
        try { Preview = await runner.PreviewAsync(Run, await me.ScopeAsync()); }
        catch (AdmissionRuleException ex) { ProblemNow(t.Rule(ex)); }
        return Page();
    }

    public async Task<IActionResult> OnPostConfirmAsync(string? fingerprint)
    {
        await LoadAsync();
        if (OpensOn is null || ClosesOn is null) { ProblemNow(t["Give an opening date and a closing date on or after it."]); return Page(); }
        try
        {
            var (round, result) = await runner.ConfirmAsync(Run, fingerprint ?? "", RoundName, OpensOn.Value, ClosesOn.Value, await me.ScopeAsync());
            Notice(t.F("{0} confirmed: {1} students allotted. They are now in the schools' logins, who can admit them until {2}.",
                t.Round(round.Name), result.Allotted.Count, round.ClosesOn.ToString("dd-MM-yyyy")));
            return RedirectToPage(new { Division });
        }
        catch (AdmissionRuleException ex) { ProblemNow(t.Rule(ex)); return Page(); }
    }

    public async Task<IActionResult> OnGetPreviewFileAsync()
    {
        await LoadAsync();
        try { return PreviewCsv.File(await runner.PreviewAsync(Run, await me.ScopeAsync()), t, $"division-round-preview-{Division}-{Year}-{Today:yyyy-MM-dd}.csv"); }
        catch (AdmissionRuleException ex) { Problem(t.Rule(ex)); return RedirectToPage(new { Division }); }
    }
}

public class UsersModel(AdmissionDb db, UserManager<AppUser> users, CurrentUser me) : AppPage
{
    public List<AppUser> List { get; private set; } = [];
    public int SchoolsWithoutLogin { get; private set; }
    [BindProperty(SupportsGet = true)] public string? Q { get; set; }
    /// <summary>A temporary password to show once, after creating a login or resetting a password.</summary>
    public (string User, string Password)? Shown { get; private set; }

    [BindProperty] public string? NewUserName { get; set; }
    [BindProperty] public string? NewDisplayName { get; set; }
    [BindProperty] public string? NewRole { get; set; }
    [BindProperty] public string? NewArea { get; set; }

    private async Task LoadAsync()
    {
        var q = db.Users.AsQueryable();
        if (!string.IsNullOrWhiteSpace(Q)) q = q.Where(u => u.UserName!.Contains(Q) || u.DisplayName.Contains(Q) || u.District!.Contains(Q));
        else q = q.Where(u => u.Role != Roles.School);
        List = await q.OrderBy(u => u.Role).ThenBy(u => u.UserName).Take(200).ToListAsync();
        SchoolsWithoutLogin = await db.Schools.CountAsync(s => !db.Users.Any(u => u.SchoolCode == s.Code));
    }

    public async Task OnGetAsync() => await LoadAsync();

    private async Task Log(string action, string user, string? details = null)
    {
        db.Audit.Add(new AuditEntry { At = DateTime.UtcNow, User = (await me.ScopeAsync()).UserName, Action = action, Entity = "User", EntityId = user, Details = details });
        await db.SaveChangesAsync();
    }

    public async Task<IActionResult> OnPostCreateAsync()
    {
        await LoadAsync();
        var name = (NewUserName ?? "").Trim().ToLowerInvariant();
        if (name.Length < 3 || int.TryParse(name, out _)) { ProblemNow("Choose a login name of at least 3 characters that is not a number (numbers are school codes)."); return Page(); }
        var role = NewRole;
        var user = new AppUser { UserName = name, DisplayName = (NewDisplayName ?? name).Trim(), Role = role ?? "" };
        switch (role)
        {
            case Roles.HeadOffice: break;
            case Roles.Division when Divisions.Names.Contains(NewArea): user.Division = NewArea; break;
            case Roles.District when NewArea is not null && Divisions.DistrictToDivision.ContainsKey(NewArea):
                user.District = NewArea!.ToUpperInvariant(); user.Division = Divisions.DistrictToDivision[NewArea]; break;
            default: ProblemNow("Choose the role, and the division or district it covers."); return Page();
        }
        var password = Passwords.Temporary();
        var r = await users.CreateAsync(user, password);
        if (!r.Succeeded) { ProblemNow(string.Join(" ", r.Errors.Select(e => e.Description))); return Page(); }
        await Log("UserCreated", name, $"{role} {user.Division ?? ""} {user.District ?? ""}");
        Shown = (name, password);
        await LoadAsync();
        return Page();
    }

    /// <summary>Creates a login for every school that has none, and downloads the list of temporary passwords once.</summary>
    public async Task<IActionResult> OnPostSchoolsAsync()
    {
        var schools = await db.Schools.Where(s => !db.Users.Any(u => u.SchoolCode == s.Code)).OrderBy(s => s.Code).ToListAsync();
        if (schools.Count == 0) { Problem("Every school already has a login."); return RedirectToPage(); }
        var sb = new StringBuilder(Csv.Line("SCHOOL CODE", "SCHOOL NAME", "DISTRICT", "LOGIN", "TEMPORARY PASSWORD") + "\n");
        // Hashing a password is deliberately slow; doing 874 one by one takes most of a minute.
        // Hash them in parallel, then save all the logins in one go.
        var created = schools.Select(s => (School: s, Password: Passwords.Temporary(), User: new AppUser
        {
            UserName = s.Code.ToString(), DisplayName = s.Name, Role = Roles.School,
            SchoolCode = s.Code, District = s.District, Division = s.Division,
        })).ToList();
        var hasher = users.PasswordHasher;
        Parallel.ForEach(created, c =>
        {
            c.User.NormalizedUserName = users.NormalizeName(c.User.UserName);
            c.User.SecurityStamp = Guid.NewGuid().ToString("N");
            c.User.ConcurrencyStamp = Guid.NewGuid().ToString();
            c.User.LockoutEnabled = true;
            c.User.PasswordHash = hasher.HashPassword(c.User, c.Password);
        });
        db.Users.AddRange(created.Select(c => c.User));
        await db.SaveChangesAsync();
        foreach (var c in created) sb.AppendLine(Csv.Line(c.School.Code, c.School.Name, c.School.District, c.School.Code, c.Password));
        await Log("SchoolLoginsCreated", "schools", $"{schools.Count} school logins");
        return Csv.File(sb, $"school-logins-{DateTime.Now:yyyy-MM-dd-HHmm}.csv");
    }

    public async Task<IActionResult> OnPostResetAsync(string id)
    {
        var u = await users.FindByIdAsync(id);
        if (u is null) return NotFound();
        var password = Passwords.Temporary();
        var token = await users.GeneratePasswordResetTokenAsync(u);
        var r = await users.ResetPasswordAsync(u, token, password);
        if (!r.Succeeded) { Problem("The password could not be reset."); return RedirectToPage(); }
        u.MustChangePassword = true;
        await users.UpdateAsync(u);
        await users.SetLockoutEndDateAsync(u, null);
        await users.ResetAccessFailedCountAsync(u);
        await users.UpdateSecurityStampAsync(u);
        await Log("PasswordReset", u.UserName!);
        Q = u.UserName;
        await LoadAsync();
        Shown = (u.UserName!, password);
        return Page();
    }

    public async Task<IActionResult> OnPostDisableAsync(string id, bool disabled)
    {
        var u = await users.FindByIdAsync(id);
        if (u is null) return NotFound();
        if (u.UserName == (await me.ScopeAsync()).UserName) { Problem("You cannot disable your own login."); return RedirectToPage(); }
        u.Disabled = disabled;
        await users.UpdateAsync(u);
        await users.UpdateSecurityStampAsync(u);
        await Log(disabled ? "UserDisabled" : "UserEnabled", u.UserName!);
        Notice($"{u.UserName} {(disabled ? "disabled" : "enabled")}.");
        return RedirectToPage(new { q = Q });
    }
}

public class StudentsModel(AdmissionDb db, YearSetting years) : AppPage
{
    [BindProperty(SupportsGet = true)] public string? Q { get; set; }
    public List<Allotment> Found { get; private set; } = [];
    public List<KreisAdmission.Core.Domain.School> Schools { get; private set; } = [];

    public async Task OnGetAsync()
    {
        if (string.IsNullOrWhiteSpace(Q)) return;
        var q = Q.Trim();
        var year = await years.GetAsync();
        Found = await db.Allotments.Include(a => a.Seat).ThenInclude(s => s!.School).Include(a => a.Round)
            .Where(a => a.Year == year && (a.AllotmentNo == q || a.SatsId == q || a.StudentName.Contains(q)))
            .OrderBy(a => a.StudentName).Take(100).ToListAsync();
        Schools = int.TryParse(q, out var code)
            ? await db.Schools.Where(s => s.Code == code).ToListAsync()
            : await db.Schools.Where(s => s.Name.Contains(q.ToUpper()) || s.Taluk.Contains(q.ToUpper())).OrderBy(s => s.Name).Take(50).ToListAsync();
    }

    public async Task<IActionResult> OnGetExportAsync([FromServices] CurrentUser me)
    {
        var year = await years.GetAsync();
        var list = await db.Allotments.Include(a => a.Seat).ThenInclude(s => s!.School).Include(a => a.Round)
            .Where(a => a.Year == year).OrderBy(a => a.Seat!.SchoolCode).ThenBy(a => a.StudentName).ToListAsync();
        var sb = new StringBuilder(Csv.Line("YEAR", "ROUND", "ALLOTMENT NO", "STUDENT NAME", "GENDER", "SCHOOL CODE", "SCHOOL NAME", "DISTRICT", "DIVISION",
            "ALLOTTED CATEGORY", "CATEGORY", "GROUP", "ORIGINAL GROUP", "SUB CATEGORY", "STATUS", "SATS ID", "ADMITTED ON", "LEFT ON", "REASON",
            "CASTE CERT CHECKED", "INCOME CERT CHECKED", "SPECIAL CERT CHECKED", "PARENT MOBILE", "LAST CHANGE", "CHANGED BY") + "\n");
        foreach (var a in list)
        {
            var s = a.Seat!;
            sb.AppendLine(Csv.Line(a.Year, a.Round!.Name, a.AllotmentNo, a.StudentName, a.Gender, s.SchoolCode, s.School!.Name, s.School.District, s.School.Division,
                s.Code, s.ReportCategory, s.Group, s.OriginalGroup, a.SubGroup, a.Status, a.SatsId, a.AdmittedOn?.ToString("yyyy-MM-dd"), a.LeftOn?.ToString("yyyy-MM-dd"), a.Reason,
                a.CasteCertificateChecked ? "Y" : "N", a.IncomeCertificateChecked ? "Y" : "N", a.SpecialCertificateChecked ? "Y" : "N", a.ParentMobile,
                a.UpdatedAt.ToString("yyyy-MM-dd HH:mm"), a.UpdatedBy));
        }
        db.Audit.Add(new AuditEntry { At = DateTime.UtcNow, User = (await me.ScopeAsync()).UserName, Action = "ExportedStudents", Entity = "Allotment", EntityId = year, Details = $"{list.Count} students" });
        await db.SaveChangesAsync();
        return Csv.File(sb, $"class6-students-{year}-{DateTime.Now:yyyy-MM-dd}.csv");
    }
}

public class AuditModel(AdmissionDb db) : AppPage
{
    [BindProperty(SupportsGet = true)] public int? School { get; set; }
    [BindProperty(SupportsGet = true)] public string? Who { get; set; }
    public List<AuditEntry> Entries { get; private set; } = [];

    public async Task OnGetAsync()
    {
        var q = db.Audit.AsQueryable();
        if (School is not null) q = q.Where(a => a.SchoolCode == School);
        if (!string.IsNullOrWhiteSpace(Who)) q = q.Where(a => a.User == Who);
        Entries = await q.OrderByDescending(a => a.At).Take(500).ToListAsync();
    }
}

/// <summary>Schools whose parent OTP failed ask here; head office issues a one-time code and reads it out to the principal.</summary>
public class OtpRequestsModel(AdmissionDb db, AdmissionService service, CurrentUser me, Text t) : AppPage
{
    public List<OtpRequest> Open { get; private set; } = [];
    public List<OtpRequest> Recent { get; private set; } = [];
    public string? IssuedCode { get; private set; }
    public OtpRequest? IssuedFor { get; private set; }

    public async Task OnGetAsync() => await LoadAsync();

    private async Task LoadAsync()
    {
        var q = db.OtpRequests.Include(r => r.Allotment).ThenInclude(a => a!.Seat).ThenInclude(s => s!.School);
        Open = await q.Where(r => r.Status == OtpRequestStatus.Open).OrderBy(r => r.RequestedAt).ToListAsync();
        Recent = await q.Where(r => r.Status != OtpRequestStatus.Open).OrderByDescending(r => r.IssuedAt ?? r.RequestedAt).Take(30).ToListAsync();
    }

    public async Task<IActionResult> OnPostIssueAsync(int id, string? reason)
    {
        var req = await db.OtpRequests.FirstOrDefaultAsync(r => r.Id == id);
        if (req is null) return NotFound();
        try
        {
            // The code is shown only on this response; it is stored only as a hash.
            IssuedCode = await service.IssueHeadOfficeCodeAsync(req.AllotmentId, reason ?? "", await me.ScopeAsync());
        }
        catch (AdmissionRuleException ex) { ProblemNow(t.Rule(ex)); }
        await LoadAsync();
        IssuedFor = Recent.FirstOrDefault(r => r.Id == id);
        Response.Headers.CacheControl = "no-store";
        return Page();
    }
}

/// <summary>SMS to parents: how many are waiting, sent and failed, and whether the provider and DLT templates are set up.</summary>
public class SmsModel(ParentMessages messages, SmsOptions options, ISmsSender sms, CurrentUser me, Text t) : AppPage
{
    public SmsOptions Options => options;
    public bool Live => sms.IsLive;
    public List<ParentSmsCount> Counts { get; private set; } = [];
    public int WithoutMobile { get; private set; }
    public List<ParentSms> Failed { get; private set; } = [];

    public int Count(ParentSmsKind kind, ParentSmsStatus status) => Counts.Where(c => c.Kind == kind && c.Status == status).Sum(c => c.Count);

    public static readonly (ParentSmsKind Kind, string Title, string Setting)[] Kinds =
    [
        (ParentSmsKind.Allotted, "Seat allotted", "Sms:AllottedTemplateId"),
        (ParentSmsKind.Admitted, "Admission confirmed", "Sms:AdmittedTemplateId"),
        (ParentSmsKind.NotJoined, "School recorded 'did not join'", "Sms:NotJoinedTemplateId"),
    ];

    public string Wording(ParentSmsKind kind) => kind switch
    {
        ParentSmsKind.Allotted => options.AllottedMessage,
        ParentSmsKind.Admitted => options.AdmittedMessage,
        _ => options.NotJoinedMessage,
    };

    public async Task OnGetAsync()
    {
        Counts = await messages.CountsAsync();
        WithoutMobile = await messages.WithoutMobileAsync();
        Failed = await messages.RecentFailedAsync();
    }

    public async Task<IActionResult> OnPostRetryAsync()
    {
        try { Notice(t.F("{0} messages will be tried again.", await messages.RetryFailedAsync(await me.ScopeAsync()))); }
        catch (AdmissionRuleException ex) { Problem(t.Rule(ex)); }
        return RedirectToPage();
    }
}
