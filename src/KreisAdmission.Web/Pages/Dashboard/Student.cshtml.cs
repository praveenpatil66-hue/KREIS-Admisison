using KreisAdmission.Core.Data;
using KreisAdmission.Core.Domain;
using KreisAdmission.Core.Services;
using KreisAdmission.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KreisAdmission.Web.Pages.Dashboard;

/// <summary>One student, for an officer: where the admission stands and every step taken, with who and when.</summary>
public class StudentModel(AdmissionDb db, CurrentUser me, TimeProvider clock) : AppPage
{
    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    public AreaScope Scope { get; private set; } = null!;
    public Allotment Student { get; private set; } = null!;
    public List<AuditEntry> History { get; private set; } = [];
    public List<ParentSms> Messages { get; private set; } = [];

    /// <summary>One line of the history: an action, or an SMS to the parent.</summary>
    public sealed record Entry(DateTime At, string User, string Title, string? Details);

    public IEnumerable<Entry> Timeline(Text t) => History
        .Where(h => h.Action is not ("FileOpened" or "ViewedStudent"))
        .Select(h => new Entry(h.At, h.User, t[ActionName(h.Action)], h.Details))
        .Concat(Messages.Select(m => new Entry(m.SentAt ?? m.CreatedAt, "SMS", t[SmsTitle(m)], $"{AreaScope.MaskMobile(m.Mobile)} · {t[SmsStatus(m.Status)]}")))
        .OrderBy(e => e.At);

    public static string SmsTitle(ParentSms m) => m.Kind switch
    {
        ParentSmsKind.Allotted => "SMS to parent: seat allotted",
        ParentSmsKind.Admitted => "SMS to parent: admission confirmed",
        _ => "SMS to parent: school recorded 'did not join'",
    };

    public static string SmsStatus(ParentSmsStatus s) => s switch
    {
        ParentSmsStatus.Sent => "Sent",
        ParentSmsStatus.Failed => "Failed",
        ParentSmsStatus.LoggedOnly => "Written to the log (no SMS provider)",
        _ => "Waiting to send",
    };
    public int SeatNo { get; private set; }
    public int Seats { get; private set; }
    public DateOnly Today => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);

    /// <summary>What each recorded action means, in words.</summary>
    public static string ActionName(string action) => action switch
    {
        "StepSaved" => "Admission step saved",
        "WaitingReason" => "Reason for waiting recorded",
        "OtpSent" => "OTP sent to the parent",
        "OtpRequested" => "School asked head office for a code",
        "OtpIssuedByHeadOffice" => "Head office issued a code",
        "Admitted" => "Admitted",
        "NotReported" => "Did not report",
        "Declined" => "Declined the seat",
        "Left" => "Left the school",
        "Reset" => "Put back to 'waiting' by head office",
        "FileUploaded" => "Document uploaded",
        "FileReplaced" => "Document replaced",
        "FileOpened" => "Document opened",
        "FollowUpUpdated" => "Hostel and TC details saved",
        "MovedToHigherOption" => "Moved to a higher option",
        "ExtraSeatApproved" => "Extra seat approved (staff child)",
        _ => action,
    };

    public async Task<IActionResult> OnGetAsync()
    {
        Scope = await me.ScopeAsync();
        var a = await Scope.Allotments(db.Allotments).Include(x => x.Seat).ThenInclude(s => s!.School).Include(x => x.Round).Include(x => x.Files)
            .FirstOrDefaultAsync(x => x.Id == Id);
        if (a is null) return NotFound();
        Student = a;
        History = await db.Audit.Where(x => x.Entity == "Allotment" && x.EntityId == a.AllotmentNo && x.SchoolCode == a.Seat!.SchoolCode)
            .OrderBy(x => x.At).ToListAsync();
        Messages = await db.ParentMessages.Where(m => m.AllotmentId == a.Id).ToListAsync();
        var numbers = await SeatNumbers.ForSchoolsAsync(db, a.Year, [a.Seat!.SchoolCode]);
        Seats = numbers.Count;
        SeatNo = numbers.GetValueOrDefault(a.SeatId);
        db.Audit.Add(new AuditEntry { At = DateTime.UtcNow, User = Scope.UserName, Action = "ViewedStudent", Entity = "Allotment", EntityId = a.AllotmentNo, SchoolCode = a.Seat.SchoolCode });
        await db.SaveChangesAsync();
        return Page();
    }
}
