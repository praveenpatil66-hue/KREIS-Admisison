using Microsoft.AspNetCore.Identity;

namespace KreisAdmission.Core.Domain;

public sealed class School
{
    public int Code { get; set; }
    public string Name { get; set; } = "";
    public string District { get; set; } = "";
    public string Division { get; set; } = "";
    public string Taluk { get; set; } = "";
    /// <summary>SC, ST, BC or GM.</summary>
    public string SchoolCategory { get; set; } = "";
    /// <summary>Scheme, e.g. MDRS, KRCRS, DBRARS.</summary>
    public string Scheme { get; set; } = "";
    /// <summary>BOYS, GIRLS or CO-EDU.</summary>
    public string Type { get; set; } = "";
    public string? Phone { get; set; }
    public List<Seat> Seats { get; set; } = [];
}

/// <summary>One class 6 seat for one admission year, as listed in the seat matrix.</summary>
public sealed class Seat
{
    public int Id { get; set; }
    public string Year { get; set; } = "";
    public int SchoolCode { get; set; }
    public School? School { get; set; }
    /// <summary>Serial number in the seat matrix.</summary>
    public int MatrixNo { get; set; }
    public string Category { get; set; } = "";
    public string? ScInternal { get; set; }
    public char Gender { get; set; }
    /// <summary>Current group: REG or A–E. Changes to REG when an unfilled special seat is converted.</summary>
    public string Group { get; set; } = SeatCode.Regular;
    /// <summary>Group in the seat matrix, never changed.</summary>
    public string OriginalGroup { get; set; } = SeatCode.Regular;
    public char Locality { get; set; }
    public DateTime? ConvertedAt { get; set; }
    public string? ConvertedBy { get; set; }
    /// <summary>Number of the last allotment round before the seat was converted.</summary>
    public int? ConvertedAfterRound { get; set; }
    /// <summary>Category, SC internal group and gender in the seat matrix, never changed (empty for seats loaded before these were kept).</summary>
    public string OriginalCategory { get; set; } = "";
    public string? OriginalScInternal { get; set; }
    public char OriginalGender { get; set; }
    /// <summary>An extra seat above the school's seats in the matrix, added by head office as an exception (a staff child).</summary>
    public bool IsExtra { get; set; }
    public string? ExtraReason { get; set; }

    /// <summary>The seat code in the seat matrix (e.g. SCAFEL), or null if the seat was never converted.</summary>
    public SeatCode? OriginalCode
    {
        get
        {
            var original = new SeatCode(
                OriginalCategory.Length > 0 ? OriginalCategory : Category,
                OriginalCategory.Length > 0 ? OriginalScInternal : ScInternal,
                OriginalGender != '\0' ? OriginalGender : Gender,
                OriginalGroup, Locality);
            return original == Code ? null : original;
        }
    }

    public SeatCode Code => new(Category, ScInternal, Gender, Group, Locality);
    public string ReportCategory => Category == "SC" && ScInternal is not null ? $"SC-{ScInternal}" : Category;
    public List<Allotment> Allotments { get; set; } = [];
}

public sealed class Round
{
    public int Id { get; set; }
    public string Year { get; set; } = "";
    public int Number { get; set; }
    public string Name { get; set; } = "";
    public DateOnly OpensOn { get; set; }
    /// <summary>Last day schools can record outcomes for this round's students.</summary>
    public DateOnly ClosesOn { get; set; }
    /// <summary>Head office can close a round early or reopen it.</summary>
    public bool ClosedByHeadOffice { get; set; }
    public DateTime ImportedAt { get; set; }
    public string ImportedBy { get; set; } = "";
    public string? SourceFile { get; set; }
    /// <summary>State round (head office) or district round (district officer).</summary>
    public RoundKind Kind { get; set; }
    /// <summary>For a district round, the district it was run for.</summary>
    public string? District { get; set; }

    public bool IsOpenOn(DateOnly today) => !ClosedByHeadOffice && today >= OpensOn && today <= ClosesOn;

    /// <summary>Closed by head office, or past its last date. A round that has not opened yet is not closed.</summary>
    public bool IsClosedOn(DateOnly today) => ClosedByHeadOffice || today > ClosesOn;
}

public enum AllotmentStatus
{
    /// <summary>Allotted, waiting for the school to record what happened.</summary>
    Allotted = 0,
    Admitted = 1,
    NotReported = 2,
    Declined = 3,
    /// <summary>Was admitted, then left the school.</summary>
    Left = 4,
    /// <summary>Was admitted here, then got a higher option in a later round; the seat is free again.</summary>
    Upgraded = 5,
}

/// <summary>Why an allotted student is not admitted yet. The school picks one; officers see them all.</summary>
public enum WaitingReason
{
    ParentNotReached = 1,
    ParentAskedForTime = 2,
    CertificatesAwaited = 3,
    ChildUnwell = 4,
    ConsideringOtherSchool = 5,
    OtpProblem = 6,
    Other = 9,
}

public enum RoundKind
{
    State = 0,
    District = 1,
    /// <summary>Head office's exceptions outside the merit rounds (staff children on extra seats).</summary>
    Exception = 2,
    /// <summary>
    /// GO 27-04-2026: head office places special children still without a seat after the district rounds on vacant special
    /// seats in other districts of the same revenue division. <see cref="Round.District"/> holds the division name.
    /// </summary>
    Division = 3,
}

/// <summary>A student from KEA's list: merit rank, category, residence and school options in order of preference.</summary>
public sealed class KeaStudent
{
    public int Id { get; set; }
    public string Year { get; set; } = "";
    /// <summary>KEA application number; unique within a year.</summary>
    public string ApplicationNo { get; set; } = "";
    /// <summary>KEA merit rank within the student's district (KEA gives district-wise ranks); no ties in a district.</summary>
    public int Rank { get; set; }
    public decimal? Marks { get; set; }
    public string Name { get; set; } = "";
    public char Gender { get; set; }
    public DateOnly? DateOfBirth { get; set; }
    /// <summary>Seat category: 2A, 2B, 3A, 3B, C1, GM, SC or ST.</summary>
    public string Category { get; set; } = "";
    /// <summary>A, B or C for SC students.</summary>
    public string? ScInternal { get; set; }
    /// <summary>Special sub-categories claimed (A1..E1), comma separated, e.g. "C2,D1"; checked by the principal at admission.</summary>
    public string? SpecialClaim { get; set; }
    public string District { get; set; } = "";
    public string Taluk { get; set; } = "";
    public string? ParentMobile { get; set; }
    /// <summary>School codes in order of preference, comma separated.</summary>
    public string Options { get; set; } = "";
    /// <summary>Why the last confirmed round gave this student no seat (a reason code), or null.</summary>
    public string? LastReason { get; set; }
    public DateTime ImportedAt { get; set; }

    public string ReportCategory => Category == "SC" && ScInternal is not null ? $"SC-{ScInternal}" : Category;
    /// <summary>Special groups claimed (A–E), in the order claimed.</summary>
    public IReadOnlyList<string> SpecialGroups => Claims.Groups(SpecialClaim);

    public IReadOnlyList<int> OptionList =>
        Options.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(int.Parse).ToList();
}

/// <summary>Helpers for comma-separated special claims such as "C2,D1".</summary>
public static class Claims
{
    public static IReadOnlyList<string> List(string? claims) =>
        (claims ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    public static IReadOnlyList<string> Groups(string? claims) => List(claims).Select(c => c[..1]).Distinct().ToList();

    /// <summary>The first claimed sub-category in group <paramref name="group"/>, e.g. "C2" for group C.</summary>
    public static string? For(string? claims, string group) => List(claims).FirstOrDefault(c => c.StartsWith(group, StringComparison.Ordinal));
}

/// <summary>
/// An application for a special seat (groups A–E). Under GO 27-04-2026 special seats are given without the entrance exam:
/// children who also wrote the exam come first (by KEA rank), then the rest in the order their applications were received.
/// </summary>
public sealed class SpecialApplication
{
    public int Id { get; set; }
    public string Year { get; set; } = "";
    public string ApplicationNo { get; set; } = "";
    /// <summary>When the application was received: first come, first allotted.</summary>
    public DateTime ReceivedAt { get; set; }
    public string Name { get; set; } = "";
    public char Gender { get; set; }
    public DateOnly? DateOfBirth { get; set; }
    public string Category { get; set; } = "";
    public string? ScInternal { get; set; }
    /// <summary>Special sub-categories claimed, comma separated, e.g. "C2,D1".</summary>
    public string Claims { get; set; } = "";
    public string District { get; set; } = "";
    public string Taluk { get; set; } = "";
    public string? ParentMobile { get; set; }
    public string Options { get; set; } = "";
    /// <summary>KEA application number, if the child also wrote the entrance exam; the two are the same child.</summary>
    public string? KeaApplicationNo { get; set; }
    /// <summary>The documents were checked; only checked applications take part in allotment.</summary>
    public bool DocumentsVerified { get; set; }
    public string? LastReason { get; set; }
    public DateTime ImportedAt { get; set; }

    public string ReportCategory => Category == "SC" && ScInternal is not null ? $"SC-{ScInternal}" : Category;
    public IReadOnlyList<string> SpecialGroups => Domain.Claims.Groups(Claims);
    public IReadOnlyList<int> OptionList =>
        Options.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(int.Parse).ToList();
}

/// <summary>A student allotted to a seat in one round, and what happened to them.</summary>
public sealed class Allotment
{
    public int Id { get; set; }
    public int RoundId { get; set; }
    public Round? Round { get; set; }
    public int SeatId { get; set; }
    public Seat? Seat { get; set; }
    public string Year { get; set; } = "";
    /// <summary>Number from the online allotment system; unique within a year.</summary>
    public string AllotmentNo { get; set; } = "";
    public string StudentName { get; set; } = "";
    public char Gender { get; set; }
    /// <summary>The KEA student this allotment was made for (null for allotments made before the website allotted seats).</summary>
    public int? KeaStudentId { get; set; }
    public KeaStudent? KeaStudent { get; set; }
    /// <summary>The special application this allotment was made for, for a child who did not write the exam.</summary>
    public int? SpecialApplicationId { get; set; }
    public SpecialApplication? SpecialApplication { get; set; }
    /// <summary>KEA rank at the time of allotment.</summary>
    public int? Rank { get; set; }
    /// <summary>Which of the student's options this school was (1 = first choice), and how many options they gave.</summary>
    public int? OptionNo { get; set; }
    public int? OptionCount { get; set; }
    /// <summary>The parent asked, at admission, to be considered for a higher option in later rounds.</summary>
    public bool WantsUpgrade { get; set; }
    /// <summary>Special sub-type (A1..E1) for special seats.</summary>
    public string? SubGroup { get; set; }
    public AllotmentStatus Status { get; set; }

    public string? SatsId { get; set; }
    public DateOnly? AdmittedOn { get; set; }
    public bool CasteCertificateChecked { get; set; }
    public bool IncomeCertificateChecked { get; set; }
    public bool SpecialCertificateChecked { get; set; }
    public string? ParentMobile { get; set; }
    public string? Reason { get; set; }
    public DateOnly? LeftOn { get; set; }

    // Student profile, recorded at admission.
    public DateOnly? DateOfBirth { get; set; }
    public string? FatherName { get; set; }
    public string? MotherName { get; set; }
    public string? GuardianName { get; set; }
    public string? GuardianMobile { get; set; }
    public string? AddressLine { get; set; }
    public string? Village { get; set; }
    public string? Taluk { get; set; }
    public string? AddressDistrict { get; set; }
    public string? Pin { get; set; }
    /// <summary>Caste certificate (RD) number; not needed for GM.</summary>
    public string? CasteCertificateNo { get; set; }
    public string? IncomeCertificateNo { get; set; }
    /// <summary>Annual family income in rupees.</summary>
    public long? AnnualIncome { get; set; }
    /// <summary>The principal certified that all original documents were verified and found correct.</summary>
    public bool DeclarationConfirmed { get; set; }
    /// <summary>How the admission was confirmed: parent's OTP, a head office code, or head office itself.</summary>
    public string? ConfirmedBy { get; set; }

    // Recorded after admission, any time in the year.
    public DateOnly? HostelJoinedOn { get; set; }
    public bool TcReceived { get; set; }
    public string? TcNumber { get; set; }

    /// <summary>The day the school first started this student's admission (the child came to school).</summary>
    public DateOnly? ReportedOn { get; set; }
    /// <summary>The last step of the admission form the school has saved (0 = not started, 1–5; 6 = admitted).</summary>
    public int DraftStep { get; set; }
    /// <summary>Why the student is still waiting, as the school last recorded it; shown to officers.</summary>
    public WaitingReason? WaitingReason { get; set; }
    public string? WaitingNote { get; set; }
    public DateTime? WaitingReasonAt { get; set; }

    public List<StudentFile> Files { get; set; } = [];

    public DateTime UpdatedAt { get; set; }
    public string UpdatedBy { get; set; } = "";

    /// <summary>Holds the seat: allotted and waiting, or admitted.</summary>
    public bool HoldsSeat => Status is AllotmentStatus.Allotted or AllotmentStatus.Admitted;
}

public sealed class AuditEntry
{
    public long Id { get; set; }
    public DateTime At { get; set; }
    public string User { get; set; } = "";
    public string Action { get; set; } = "";
    public string Entity { get; set; } = "";
    public string? EntityId { get; set; }
    public int? SchoolCode { get; set; }
    public string? Details { get; set; }
}

public static class Roles
{
    public const string HeadOffice = "HeadOffice";
    public const string Division = "Division";
    public const string District = "District";
    public const string School = "School";
    public static readonly string[] All = [HeadOffice, Division, District, School];
}

public sealed class AppUser : IdentityUser
{
    public string DisplayName { get; set; } = "";
    public string Role { get; set; } = Roles.School;
    public int? SchoolCode { get; set; }
    public string? District { get; set; }
    public string? Division { get; set; }
    public bool MustChangePassword { get; set; } = true;
    public bool Disabled { get; set; }
}

public sealed class Setting
{
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
}

public enum FileKind
{
    Photo = 0,
    CasteCertificate = 1,
    IncomeCertificate = 2,
    SpecialCertificate = 3,
    TransferCertificate = 4,
    BirthCertificate = 5,
}

/// <summary>A student's photo or scanned document. The file itself is kept on disk, outside the website folder.</summary>
public sealed class StudentFile
{
    public int Id { get; set; }
    public int AllotmentId { get; set; }
    public Allotment? Allotment { get; set; }
    public FileKind Kind { get; set; }
    public string FileName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long Size { get; set; }
    /// <summary>Path under the uploads folder, e.g. 2027-28/268/3f2a….jpg.</summary>
    public string StoredName { get; set; } = "";
    public DateTime UploadedAt { get; set; }
    public string UploadedBy { get; set; } = "";
}

public enum OtpSource { Sms = 0, HeadOffice = 1 }

/// <summary>A one-time code that confirms one student's admission. Only a hash of the code is kept.</summary>
public sealed class AdmissionOtp
{
    public int Id { get; set; }
    public int AllotmentId { get; set; }
    public OtpSource Source { get; set; }
    public string CodeHash { get; set; } = "";
    public string Salt { get; set; } = "";
    /// <summary>The parent's mobile the SMS went to (SMS codes only).</summary>
    public string? SentTo { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public int WrongTries { get; set; }
    public DateTime? UsedAt { get; set; }
    public string CreatedBy { get; set; } = "";
    /// <summary>Head office's reason for issuing a code.</summary>
    public string? Reason { get; set; }
}

public enum ParentSmsKind { Allotted = 1, Admitted = 2, NotJoined = 3 }

public enum ParentSmsStatus
{
    /// <summary>Waiting to be sent.</summary>
    Queued = 0,
    Sent = 1,
    /// <summary>The provider refused it or could not be reached, five times.</summary>
    Failed = 2,
    /// <summary>No SMS provider is set up (test computer): the message was written to the log.</summary>
    LoggedOnly = 3,
}

/// <summary>
/// An SMS to a student's parent: seat allotted, admission confirmed, or the school recorded that the student
/// did not join. Queued with the change itself and sent by a background sender, so a slow SMS service never
/// holds up a school.
/// </summary>
public sealed class ParentSms
{
    public int Id { get; set; }
    public int AllotmentId { get; set; }
    public Allotment? Allotment { get; set; }
    public ParentSmsKind Kind { get; set; }
    /// <summary>10 digits.</summary>
    public string Mobile { get; set; } = "";
    public string Text { get; set; } = "";
    public ParentSmsStatus Status { get; set; }
    public int Tries { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? LastTryAt { get; set; }
    public DateTime? SentAt { get; set; }
    public string? Error { get; set; }
}

public enum OtpRequestStatus { Open = 0, Issued = 1, Cancelled = 2 }

/// <summary>A school asking head office for a code because the parent's OTP did not work.</summary>
public sealed class OtpRequest
{
    public int Id { get; set; }
    public int AllotmentId { get; set; }
    public Allotment? Allotment { get; set; }
    public int SchoolCode { get; set; }
    public DateTime RequestedAt { get; set; }
    public string RequestedBy { get; set; } = "";
    public string? Note { get; set; }
    public OtpRequestStatus Status { get; set; }
    public DateTime? IssuedAt { get; set; }
    public string? IssuedBy { get; set; }
}
