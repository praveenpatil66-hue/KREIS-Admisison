using System.Text.RegularExpressions;
using KreisAdmission.Core.Data;
using KreisAdmission.Core.Domain;
using Microsoft.EntityFrameworkCore;

namespace KreisAdmission.Core.Services;

public sealed class AdmissionRuleException(string message) : Exception(message);

public sealed record AdmitDetails(
    string SatsId,
    DateOnly AdmittedOn,
    bool CasteCertificateChecked,
    bool IncomeCertificateChecked,
    bool SpecialCertificateChecked,
    string ParentMobile);

/// <summary>Records what happened to each allotted student, enforcing the admission rules.</summary>
public sealed partial class AdmissionService(AdmissionDb db, TimeProvider clock)
{
    private DateOnly Today => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);

    [GeneratedRegex(@"^[0-9]{6,12}$")] private static partial Regex SatsPattern();
    [GeneratedRegex(@"^[6-9][0-9]{9}$")] private static partial Regex MobilePattern();

    public static string? NormaliseMobile(string? m)
    {
        if (string.IsNullOrWhiteSpace(m)) return null;
        var digits = new string(m.Where(char.IsDigit).ToArray());
        if (digits.Length == 12 && digits.StartsWith("91")) digits = digits[2..];
        if (digits.Length == 11 && digits.StartsWith('0')) digits = digits[1..];
        return digits;
    }

    private async Task<Allotment> LoadForChange(int allotmentId, AreaScope who)
    {
        var a = await who.Allotments(db.Allotments)
            .Include(x => x.Round).Include(x => x.Seat).ThenInclude(s => s!.School)
            .FirstOrDefaultAsync(x => x.Id == allotmentId)
            ?? throw new AdmissionRuleException("Student not found.");
        if (!(who.IsSchool || who.IsHeadOffice))
            throw new AdmissionRuleException("Only the school or head office can change a student's status.");
        return a;
    }

    private void RequireOpenRound(Allotment a, AreaScope who)
    {
        if (who.IsHeadOffice) return; // head office may correct at any time
        if (!a.Round!.IsOpenOn(Today))
            throw new AdmissionRuleException($"{a.Round.Name} is closed. Ask head office to correct this student's status.");
    }

    public async Task AdmitAsync(int allotmentId, AdmitDetails d, AreaScope who)
    {
        var a = await LoadForChange(allotmentId, who);
        RequireOpenRound(a, who);
        if (a.Status is not (AllotmentStatus.Allotted or AllotmentStatus.NotReported or AllotmentStatus.Declined))
            throw new AdmissionRuleException("This student is already admitted or has left.");
        if (a.Status != AllotmentStatus.Allotted)
        {
            // Changing a not-reported/declined student back to admitted: the seat must still be free.
            var taken = await db.Allotments.AnyAsync(x => x.SeatId == a.SeatId && x.Id != a.Id &&
                (x.Status == AllotmentStatus.Allotted || x.Status == AllotmentStatus.Admitted));
            if (taken) throw new AdmissionRuleException("This seat has been given to another student.");
        }

        var sats = (d.SatsId ?? "").Trim();
        if (!SatsPattern().IsMatch(sats))
            throw new AdmissionRuleException("Enter the student's SATS ID (6 to 12 digits).");
        var duplicate = await db.Allotments.Where(x => x.Year == a.Year && x.Id != a.Id && x.SatsId == sats &&
                (x.Status == AllotmentStatus.Admitted || x.Status == AllotmentStatus.Allotted))
            .Select(x => new { x.Seat!.SchoolCode, x.StudentName }).FirstOrDefaultAsync();
        if (duplicate is not null)
            throw new AdmissionRuleException($"SATS ID {sats} is already used for a student admitted in school {duplicate.SchoolCode}.");

        if (d.AdmittedOn > Today) throw new AdmissionRuleException("The admission date cannot be in the future.");
        if (d.AdmittedOn < a.Round!.OpensOn) throw new AdmissionRuleException("The admission date is before this round started.");

        var mobile = NormaliseMobile(d.ParentMobile);
        if (mobile is null || !MobilePattern().IsMatch(mobile))
            throw new AdmissionRuleException("Enter the parent's 10-digit mobile number.");

        var seat = a.Seat!;
        if (seat.Category != "GM" && !d.CasteCertificateChecked)
            throw new AdmissionRuleException("Check the caste certificate before admitting.");
        if (!d.IncomeCertificateChecked)
            throw new AdmissionRuleException("Check the income certificate before admitting.");
        if (seat.OriginalGroup != SeatCode.Regular && seat.Group != SeatCode.Regular && !d.SpecialCertificateChecked)
            throw new AdmissionRuleException($"Check the special category {seat.Group} certificate before admitting.");

        var before = Describe(a);
        a.Status = AllotmentStatus.Admitted;
        a.SatsId = sats;
        a.AdmittedOn = d.AdmittedOn;
        a.CasteCertificateChecked = d.CasteCertificateChecked;
        a.IncomeCertificateChecked = d.IncomeCertificateChecked;
        a.SpecialCertificateChecked = d.SpecialCertificateChecked;
        a.ParentMobile = mobile;
        a.Reason = null;
        a.LeftOn = null;
        await SaveChange(a, who, "Admitted", before);
    }

    public Task MarkNotReportedAsync(int allotmentId, string? reason, AreaScope who) =>
        MarkNotJoined(allotmentId, AllotmentStatus.NotReported, reason, who);

    public Task MarkDeclinedAsync(int allotmentId, string? reason, AreaScope who) =>
        MarkNotJoined(allotmentId, AllotmentStatus.Declined, reason, who);

    private async Task MarkNotJoined(int allotmentId, AllotmentStatus status, string? reason, AreaScope who)
    {
        var a = await LoadForChange(allotmentId, who);
        RequireOpenRound(a, who);
        if (a.Status == AllotmentStatus.Left)
            throw new AdmissionRuleException("This student was admitted and has left. Their record cannot be changed to 'did not join'.");
        if (a.Status == AllotmentStatus.Admitted && !who.IsHeadOffice)
            throw new AdmissionRuleException("This student is admitted. If they left the school, record that they left.");
        if (status == AllotmentStatus.Declined && string.IsNullOrWhiteSpace(reason))
            throw new AdmissionRuleException("Enter the reason the student declined.");
        var before = Describe(a);
        a.Status = status;
        a.Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        a.AdmittedOn = null;
        await SaveChange(a, who, status.ToString(), before);
    }

    public async Task MarkLeftAsync(int allotmentId, DateOnly leftOn, string reason, AreaScope who)
    {
        var a = await LoadForChange(allotmentId, who);
        if (a.Status != AllotmentStatus.Admitted) throw new AdmissionRuleException("Only an admitted student can be recorded as having left.");
        if (string.IsNullOrWhiteSpace(reason)) throw new AdmissionRuleException("Enter the reason the student left.");
        if (leftOn > Today) throw new AdmissionRuleException("The date the student left cannot be in the future.");
        if (a.AdmittedOn is { } on && leftOn < on) throw new AdmissionRuleException("The date the student left is before their admission date.");
        var before = Describe(a);
        a.Status = AllotmentStatus.Left;
        a.LeftOn = leftOn;
        a.Reason = reason.Trim();
        await SaveChange(a, who, "Left", before);
    }

    /// <summary>Head office: put a student back to "allotted, waiting" to correct a mistake.</summary>
    public async Task ResetAsync(int allotmentId, AreaScope who)
    {
        if (!who.IsHeadOffice) throw new AdmissionRuleException("Only head office can reset a student's status.");
        var a = await LoadForChange(allotmentId, who);
        var taken = await db.Allotments.AnyAsync(x => x.SeatId == a.SeatId && x.Id != a.Id &&
            (x.Status == AllotmentStatus.Allotted || x.Status == AllotmentStatus.Admitted));
        if (taken && !a.HoldsSeat) throw new AdmissionRuleException("This seat has been given to another student.");
        var before = Describe(a);
        a.Status = AllotmentStatus.Allotted;
        a.AdmittedOn = null; a.LeftOn = null; a.Reason = null;
        await SaveChange(a, who, "Reset", before);
    }

    private static string Describe(Allotment a) =>
        $"{a.Status}" + (a.SatsId is null ? "" : $", SATS {a.SatsId}") + (a.AdmittedOn is null ? "" : $", admitted {a.AdmittedOn:yyyy-MM-dd}") +
        (a.LeftOn is null ? "" : $", left {a.LeftOn:yyyy-MM-dd}") + (a.Reason is null ? "" : $", reason: {a.Reason}");

    private async Task SaveChange(Allotment a, AreaScope who, string action, string before)
    {
        a.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        a.UpdatedBy = who.UserName;
        db.Audit.Add(new AuditEntry
        {
            At = a.UpdatedAt, User = who.UserName, Action = action, Entity = "Allotment", EntityId = a.AllotmentNo,
            SchoolCode = a.Seat!.SchoolCode, Details = $"{before} → {Describe(a)}",
        });
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Turns every special seat (A–E) that no student holds into a regular seat of the same
    /// social category, gender and local/non-local. Returns how many seats were converted.
    /// </summary>
    public async Task<int> ConvertVacantSpecialSeatsAsync(string year, AreaScope who, bool dryRun = false)
    {
        if (!who.IsHeadOffice) throw new AdmissionRuleException("Only head office can convert special seats.");
        var seats = await db.Seats
            .Where(s => s.Year == year && s.Group != SeatCode.Regular &&
                        !s.Allotments.Any(a => a.Status == AllotmentStatus.Allotted || a.Status == AllotmentStatus.Admitted))
            .ToListAsync();
        if (dryRun) return seats.Count;
        var now = clock.GetUtcNow().UtcDateTime;
        foreach (var s in seats)
        {
            s.Group = SeatCode.Regular;
            s.ConvertedAt = now;
            s.ConvertedBy = who.UserName;
        }
        db.Audit.Add(new AuditEntry
        {
            At = now, User = who.UserName, Action = "SpecialSeatsConverted", Entity = "Seat", EntityId = year,
            Details = $"{seats.Count} vacant special seats converted to regular: " +
                      string.Join(", ", seats.GroupBy(s => s.OriginalGroup).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}")),
        });
        await db.SaveChangesAsync();
        return seats.Count;
    }
}
