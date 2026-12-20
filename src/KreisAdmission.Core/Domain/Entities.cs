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
