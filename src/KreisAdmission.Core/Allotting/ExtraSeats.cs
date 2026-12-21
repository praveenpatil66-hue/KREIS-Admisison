using KreisAdmission.Core.Data;
using KreisAdmission.Core.Domain;
using KreisAdmission.Core.Import;
using KreisAdmission.Core.Services;
using Microsoft.EntityFrameworkCore;

namespace KreisAdmission.Core.Allotting;

/// <summary>A staff member's child to be admitted on an extra seat, as an exception (GO 19-06-2021 para 12, as amended 21-12-2022).</summary>
public sealed record StaffChild(int School, string Name, char Gender, string Category, string Reason, DateOnly LastDate, string? ParentMobile = null);

public sealed record ExtraSeatLine(Seat Seat, Allotment? Student);

/// <summary>
/// Children of a residential school's permanent or outsourced staff may be admitted above the school's seats, as an exception
/// approved by head office. Each gets an extra seat of their own, marked as extra, outside the merit rounds and outside the
/// seat matrix totals. The school admits the child through the website like any other student.
/// </summary>
public sealed class ExtraSeats(AdmissionDb db, TimeProvider clock)
{
    public const string RoundName = "Staff children (exception)";

    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private DateOnly Today => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);

    public async Task<Allotment> AddStaffChildAsync(string year, StaffChild c, AreaScope who)
    {
        if (!who.IsHeadOffice) throw new AdmissionRuleException("Only head office can approve an extra seat.");
        var school = await db.Schools.FindAsync(c.School) ?? throw new AdmissionRuleException("School {0} is not in the list of schools.", c.School);
        if (!await db.Seats.AnyAsync(s => s.Year == year && s.SchoolCode == c.School))
            throw new AdmissionRuleException("School {0} has no seats in the {1} seat matrix.", c.School, year);
        var name = (c.Name ?? "").Trim();
        if (name.Length == 0) throw new AdmissionRuleException("Enter the child's name.");
        if (name.Length > 150) name = name[..150];
        if (c.Gender is not ('M' or 'F')) throw new AdmissionRuleException("Choose boy or girl.");
        var type = school.Type.ToUpperInvariant();
        if ((type.Contains("GIRL") && c.Gender != 'F') || (type.Contains("BOY") && c.Gender != 'M'))
            throw new AdmissionRuleException("School {0} is a {1} school.", c.School, school.Type);
        if (!KeaImport.TryCategory(c.Category ?? "", out var cat, out var sc))
            throw new AdmissionRuleException("Choose the child's category.");
        var reason = (c.Reason ?? "").Trim();
        if (reason.Length < 10) throw new AdmissionRuleException("Write why the exception is approved (the staff member, post and order number).");
        if (reason.Length > 250) reason = reason[..250];
        if (c.LastDate < Today) throw new AdmissionRuleException("The last date for the school is in the past.");
        string? mobile = null;
        if (!string.IsNullOrWhiteSpace(c.ParentMobile))
        {
            mobile = AdmissionService.NormaliseMobile(c.ParentMobile);
            if (mobile is null || mobile.Length != 10 || mobile[0] < '6') throw new AdmissionRuleException("Enter the parent's 10-digit mobile number.");
        }

        await using var tx = await db.Database.BeginTransactionAsync();
        var now = Now;
        var round = await db.Rounds.FirstOrDefaultAsync(r => r.Year == year && r.Kind == RoundKind.Exception);
        if (round is null)
        {
            round = new Round
            {
                Year = year, Number = (await db.Rounds.Where(r => r.Year == year).MaxAsync(r => (int?)r.Number) ?? 0) + 1,
                Name = RoundName, Kind = RoundKind.Exception, OpensOn = Today, ClosesOn = c.LastDate, ImportedAt = now, ImportedBy = who.UserName,
            };
            db.Rounds.Add(round);
        }
        else
        {
            if (c.LastDate > round.ClosesOn) round.ClosesOn = c.LastDate;
            if (round.OpensOn > Today) round.OpensOn = Today;
        }
        var matrixNo = (await db.Seats.Where(s => s.Year == year).MaxAsync(s => (int?)s.MatrixNo) ?? 0) + 1;
        var seat = new Seat
        {
            Year = year, SchoolCode = c.School, MatrixNo = matrixNo, Category = cat, ScInternal = sc, Gender = c.Gender,
            Group = SeatCode.Regular, OriginalGroup = SeatCode.Regular, OriginalCategory = cat, OriginalScInternal = sc, OriginalGender = c.Gender,
            Locality = 'N', IsExtra = true, ExtraReason = reason,
        };
        db.Seats.Add(seat);
        var a = new Allotment
        {
            Round = round, Seat = seat, Year = year, AllotmentNo = $"STAFF/{c.School}/{matrixNo}", StudentName = name.ToUpperInvariant(),
            Gender = c.Gender, ParentMobile = mobile, Status = AllotmentStatus.Allotted, Reason = "Staff child (exception): " + reason,
            UpdatedAt = now, UpdatedBy = who.UserName,
        };
        db.Allotments.Add(a);
        db.Audit.Add(new AuditEntry { At = now, User = who.UserName, Action = "ExtraSeatApproved", Entity = "Allotment", EntityId = a.AllotmentNo,
            SchoolCode = c.School, Details = $"{a.StudentName}, {(c.Gender == 'F' ? "girl" : "boy")}, {(sc is null ? cat : $"SC-{sc}")}: {reason}" });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return a;
    }

    public async Task<List<ExtraSeatLine>> ListAsync(string year, AreaScope who)
    {
        var seats = await who.Seats(db.Seats).Where(s => s.Year == year && s.IsExtra).Include(s => s.School)
            .Include(s => s.Allotments).OrderBy(s => s.SchoolCode).ThenBy(s => s.MatrixNo).ToListAsync();
        return seats.Select(s => new ExtraSeatLine(s, s.Allotments.OrderByDescending(a => a.Id).FirstOrDefault())).ToList();
    }
}
