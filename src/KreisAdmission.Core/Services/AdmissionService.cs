using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using KreisAdmission.Core.Data;
using KreisAdmission.Core.Domain;
using Microsoft.EntityFrameworkCore;

namespace KreisAdmission.Core.Services;

/// <summary>A rule the user broke. <see cref="Template"/> is the English text with {0}-style
/// places for <see cref="Args"/>, so the website can show it in Kannada.</summary>
public sealed class AdmissionRuleException(string template, params object?[] args)
    : Exception(args.Length == 0 ? template : string.Format(System.Globalization.CultureInfo.InvariantCulture, template, args))
{
    public string Template { get; } = template;
    public object?[] Args { get; } = args;
}

public sealed record AdmitDetails(
    string SatsId,
    DateOnly AdmittedOn,
    bool CasteCertificateChecked,
    bool IncomeCertificateChecked,
    bool SpecialCertificateChecked,
    string ParentMobile)
{
    public DateOnly? DateOfBirth { get; init; }
    public string? FatherName { get; init; }
    public string? MotherName { get; init; }
    public string? GuardianName { get; init; }
    public string? GuardianMobile { get; init; }
    public string? AddressLine { get; init; }
    public string? Village { get; init; }
    public string? Taluk { get; init; }
    public string? AddressDistrict { get; init; }
    public string? Pin { get; init; }
    public string? CasteCertificateNo { get; init; }
    public string? IncomeCertificateNo { get; init; }
    public long? AnnualIncome { get; init; }
    /// <summary>The principal's tick: all original documents verified and found correct.</summary>
    public bool Declaration { get; init; }
    /// <summary>The OTP the parent received, or the code head office issued.</summary>
    public string? Otp { get; init; }
    /// <summary>The parent wants the student considered for a higher option in later rounds.</summary>
    public bool WantsUpgrade { get; init; }
}

public sealed record FollowUp(DateOnly? HostelJoinedOn, bool TcReceived, string? TcNumber);

/// <summary>Records what happened to each allotted student, enforcing the admission rules.</summary>
public sealed partial class AdmissionService(AdmissionDb db, TimeProvider clock, ISmsSender sms, SmsOptions smsOptions)
{
    private DateOnly Today => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public static readonly TimeSpan OtpLifetime = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan OtpResendAfter = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan HeadOfficeCodeLifetime = TimeSpan.FromHours(24);
    public const int OtpMaxWrongTries = 3;
    public const int HeadOfficeCodeMaxWrongTries = 5;
    public const int OtpMaxPerDay = 5;

    [GeneratedRegex(@"^[0-9]{6,12}$")] private static partial Regex SatsPattern();
    [GeneratedRegex(@"^[6-9][0-9]{9}$")] private static partial Regex MobilePattern();
    [GeneratedRegex(@"^[1-9][0-9]{5}$")] private static partial Regex PinPattern();
    [GeneratedRegex(@"^[0-9]{6}$")] private static partial Regex OtpPattern();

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
            throw new AdmissionRuleException("{0} is closed. Ask head office to correct this student's status.", a.Round.Name);
    }

    private static string Required(string? value, string message, int max = 150)
    {
        var v = (value ?? "").Trim();
        if (v.Length == 0) throw new AdmissionRuleException(message);
        return v.Length > max ? v[..max] : v;
    }

    /// <summary>The admission form's steps: 1 student, 2 parents and guardian, 3 address, 4 certificates, 5 photo, 6 confirm.</summary>
    public const int AdmissionSteps = 6;

    /// <summary>Checks the student can still be admitted here (status, seat, no later seat elsewhere).</summary>
    private async Task<Allotment> LoadForAdmissionAsync(int allotmentId, AreaScope who)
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
        if (a.KeaStudentId is not null || a.SpecialApplicationId is not null)
        {
            int? kea = a.KeaStudentId, special = a.SpecialApplicationId;
            var elsewhere = await db.Allotments.Where(x => x.Id != a.Id &&
                    ((kea != null && x.KeaStudentId == kea) || (kea == null && special != null && x.SpecialApplicationId == special)) &&
                    (x.Status == AllotmentStatus.Allotted || x.Status == AllotmentStatus.Admitted))
                .Select(x => (int?)x.Seat!.SchoolCode).FirstOrDefaultAsync();
            if (elsewhere is not null)
                throw new AdmissionRuleException("This student now has a seat in school {0} from a later round.", elsewhere);
        }
        return a;
    }

    /// <summary>Checks the rules of one step of the admission form (the OTP is checked separately).</summary>
    private async Task CheckStepAsync(int step, Allotment a, AdmitDetails d)
    {
        switch (step)
        {
            case 1:
                var sats = (d.SatsId ?? "").Trim();
                if (!SatsPattern().IsMatch(sats))
                    throw new AdmissionRuleException("Enter the student's SATS ID (6 to 12 digits).");
                var duplicate = await db.Allotments.Where(x => x.Year == a.Year && x.Id != a.Id && x.SatsId == sats &&
                        x.Status == AllotmentStatus.Admitted)
                    .Select(x => new { x.Seat!.SchoolCode }).FirstOrDefaultAsync();
                if (duplicate is not null)
                    throw new AdmissionRuleException("SATS ID {0} is already used for a student admitted in school {1}.", sats, duplicate.SchoolCode);
                if (d.AdmittedOn > Today) throw new AdmissionRuleException("The admission date cannot be in the future.");
                if (d.AdmittedOn < a.Round!.OpensOn) throw new AdmissionRuleException("The admission date is before this round started.");
                if (d.DateOfBirth is not { } dob) throw new AdmissionRuleException("Enter the student's date of birth as dd-mm-yyyy.");
                if (dob > d.AdmittedOn) throw new AdmissionRuleException("The date of birth cannot be after the admission date.");
                var age = d.AdmittedOn.Year - dob.Year - (d.AdmittedOn < dob.AddYears(d.AdmittedOn.Year - dob.Year) ? 1 : 0);
                if (age < 5 || age > 20) throw new AdmissionRuleException("Check the date of birth: the student would be {0} years old.", age);
                break;
            case 2:
                Required(d.FatherName, "Enter the father's name.");
                Required(d.MotherName, "Enter the mother's name.");
                var mobile = NormaliseMobile(d.ParentMobile);
                if (mobile is null || !MobilePattern().IsMatch(mobile))
                    throw new AdmissionRuleException("Enter the parent's 10-digit mobile number.");
                Required(d.GuardianName, "Enter the guardian's name.");
                var guardianMobile = NormaliseMobile(d.GuardianMobile);
                if (guardianMobile is null || !MobilePattern().IsMatch(guardianMobile))
                    throw new AdmissionRuleException("Enter the guardian's 10-digit mobile number.");
                break;
            case 3:
                Required(d.AddressLine, "Enter the house / street of the address.", 200);
                Required(d.Village, "Enter the village or town.", 100);
                Required(d.Taluk, "Enter the taluk.", 60);
                Required(d.AddressDistrict, "Enter the district of the address.", 60);
                if (!PinPattern().IsMatch((d.Pin ?? "").Trim())) throw new AdmissionRuleException("Enter the 6-digit PIN code.");
                break;
            case 4:
                var seat = a.Seat!;
                if (seat.Category != "GM")
                {
                    if (!d.CasteCertificateChecked) throw new AdmissionRuleException("Check the caste certificate before admitting.");
                    Required(d.CasteCertificateNo, "Enter the caste certificate (RD) number.", 40);
                }
                if (!d.IncomeCertificateChecked)
                    throw new AdmissionRuleException("Check the income certificate before admitting.");
                Required(d.IncomeCertificateNo, "Enter the income certificate number.", 40);
                if (d.AnnualIncome is not { } income || income < 0) throw new AdmissionRuleException("Enter the annual family income in rupees.");
                if (seat.OriginalGroup != SeatCode.Regular && seat.Group != SeatCode.Regular && !d.SpecialCertificateChecked)
                    throw new AdmissionRuleException("Check the special category {0} certificate before admitting.", seat.Group);
                break;
            case 5:
                if (!await db.StudentFiles.AnyAsync(f => f.AllotmentId == a.Id && f.Kind == FileKind.Photo))
                    throw new AdmissionRuleException("Upload the student's photo before admitting.");
                break;
            case 6:
                if (!d.Declaration)
                    throw new AdmissionRuleException("Tick the declaration that all original documents were verified and found correct.");
                break;
        }
    }

    /// <summary>Checks every admission rule except the OTP. Returns the student, loaded for change.</summary>
    private async Task<(Allotment Student, string Sats, string Mobile, string GuardianMobile)> ValidateAsync(int allotmentId, AdmitDetails d, AreaScope who)
    {
        if (who.IsSchool) d = d with { AdmittedOn = Today };
        var a = await LoadForAdmissionAsync(allotmentId, who);
        for (var step = 1; step <= AdmissionSteps; step++) await CheckStepAsync(step, a, d);
        return (a, d.SatsId!.Trim(), NormaliseMobile(d.ParentMobile)!, NormaliseMobile(d.GuardianMobile)!);
    }

    /// <summary>
    /// Saves one step of the admission form so the school can stop and carry on later. The student stays
    /// "waiting" until the last step is confirmed with the parent's OTP. The first save records the day the
    /// student reported at the school.
    /// </summary>
    public async Task SaveStepAsync(int allotmentId, int step, AdmitDetails d, AreaScope who)
    {
        if (step is < 1 or >= AdmissionSteps) throw new AdmissionRuleException("Student not found.");
        if (who.IsSchool) d = d with { AdmittedOn = Today };
        var a = await LoadForAdmissionAsync(allotmentId, who);
        await CheckStepAsync(step, a, d);
        var before = Describe(a);
        switch (step)
        {
            case 1: a.SatsId = d.SatsId!.Trim(); a.DateOfBirth = d.DateOfBirth; break;
            case 2:
                a.FatherName = d.FatherName!.Trim(); a.MotherName = d.MotherName!.Trim();
                a.ParentMobile = NormaliseMobile(d.ParentMobile);
                a.GuardianName = d.GuardianName!.Trim(); a.GuardianMobile = NormaliseMobile(d.GuardianMobile);
                break;
            case 3:
                a.AddressLine = d.AddressLine!.Trim(); a.Village = d.Village!.Trim(); a.Taluk = d.Taluk!.Trim();
                a.AddressDistrict = d.AddressDistrict!.Trim(); a.Pin = d.Pin!.Trim();
                break;
            case 4:
                a.CasteCertificateChecked = d.CasteCertificateChecked; a.CasteCertificateNo = d.CasteCertificateNo?.Trim();
                a.IncomeCertificateChecked = d.IncomeCertificateChecked; a.IncomeCertificateNo = d.IncomeCertificateNo!.Trim();
                a.AnnualIncome = d.AnnualIncome; a.SpecialCertificateChecked = d.SpecialCertificateChecked;
                break;
        }
        a.ReportedOn ??= Today;
        a.DraftStep = Math.Max(a.DraftStep, step);
        await SaveChange(a, who, "StepSaved", before, $" (step {step} of {AdmissionSteps} saved)");
    }

    /// <summary>Records why a student is still waiting, so officers can see where admissions are held up.</summary>
    public async Task SetWaitingReasonAsync(int allotmentId, WaitingReason reason, string? note, AreaScope who)
    {
        var a = await LoadForChange(allotmentId, who);
        RequireOpenRound(a, who);
        if (a.Status != AllotmentStatus.Allotted) throw new AdmissionRuleException("This student is already admitted or has left.");
        if (!Enum.IsDefined(reason)) throw new AdmissionRuleException("Choose why the student is still waiting.");
        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim()[..Math.Min(note.Trim().Length, 300)];
        if (reason == WaitingReason.Other && note is null) throw new AdmissionRuleException("Write the reason in a few words.");
        var before = Describe(a);
        a.WaitingReason = reason;
        a.WaitingNote = note;
        a.WaitingReasonAt = Now;
        await SaveChange(a, who, "WaitingReason", before, $" (waiting: {reason}{(note is null ? "" : ", " + note)})");
    }

    /// <summary>
    /// Admits the student. A school must give the OTP sent to the parent's mobile (or a code head office issued);
    /// head office itself can admit without one.
    /// </summary>
    public async Task AdmitAsync(int allotmentId, AdmitDetails d, AreaScope who)
    {
        if (who.IsSchool) d = d with { AdmittedOn = Today }; // a school cannot back-date an admission
        var (a, sats, mobile, guardianMobile) = await ValidateAsync(allotmentId, d, who);
        string confirmedBy;
        if (who.IsHeadOffice && string.IsNullOrWhiteSpace(d.Otp)) confirmedBy = "HeadOffice";
        else confirmedBy = await ConsumeOtpAsync(a, mobile, d.Otp);

        var seat = a.Seat!;
        var before = Describe(a);
        a.Status = AllotmentStatus.Admitted;
        a.SatsId = sats;
        a.AdmittedOn = d.AdmittedOn;
        a.CasteCertificateChecked = d.CasteCertificateChecked;
        a.IncomeCertificateChecked = d.IncomeCertificateChecked;
        a.SpecialCertificateChecked = d.SpecialCertificateChecked;
        a.ParentMobile = mobile;
        a.DateOfBirth = d.DateOfBirth;
        a.FatherName = d.FatherName!.Trim();
        a.MotherName = d.MotherName!.Trim();
        a.GuardianName = d.GuardianName!.Trim();
        a.GuardianMobile = guardianMobile;
        a.AddressLine = d.AddressLine!.Trim();
        a.Village = d.Village!.Trim();
        a.Taluk = d.Taluk!.Trim();
        a.AddressDistrict = d.AddressDistrict!.Trim();
        a.Pin = d.Pin!.Trim();
        a.CasteCertificateNo = seat.Category == "GM" ? d.CasteCertificateNo?.Trim() : d.CasteCertificateNo!.Trim();
        a.IncomeCertificateNo = d.IncomeCertificateNo!.Trim();
        a.AnnualIncome = d.AnnualIncome;
        a.DeclarationConfirmed = true;
        a.ConfirmedBy = confirmedBy;
        // Only a student who did not get their first option can ask for a higher one.
        a.WantsUpgrade = d.WantsUpgrade && a.OptionNo is > 1;
        a.Reason = null;
        a.LeftOn = null;
        a.ReportedOn ??= a.AdmittedOn;
        a.DraftStep = AdmissionSteps;
        a.WaitingReason = null;
        a.WaitingNote = null;
        ParentMessages.Queue(db, smsOptions, ParentSmsKind.Admitted, a, a.AdmittedOn!.Value, Now);
        await SaveChange(a, who, "Admitted", before, $" (confirmed by {confirmedBy}){(a.WantsUpgrade ? ", wants a higher option" : "")}");
    }

    private static string Hash(string salt, int allotmentId, string code) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{salt}:{allotmentId}:{code}")));

    private static (string Code, string Salt, string HashValue) NewCode(int allotmentId)
    {
        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        var salt = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
        return (code, salt, Hash(salt, allotmentId, code));
    }

    /// <summary>Checks the code against this student's live OTPs; marks the matching one used. Returns how it was confirmed.</summary>
    private async Task<string> ConsumeOtpAsync(Allotment a, string parentMobile, string? code)
    {
        code = (code ?? "").Trim();
        if (!OtpPattern().IsMatch(code))
            throw new AdmissionRuleException("Enter the 6-digit OTP sent to the parent's mobile.");
        var now = Now;
        var live = await db.AdmissionOtps.Where(o => o.AllotmentId == a.Id && o.UsedAt == null && o.ExpiresAt > now).ToListAsync();
        live = live.Where(o => o.WrongTries < (o.Source == OtpSource.Sms ? OtpMaxWrongTries : HeadOfficeCodeMaxWrongTries)).ToList();
        if (live.Count == 0)
            throw new AdmissionRuleException("There is no valid OTP for this student. Send a new OTP, or request one from head office.");
        var match = live.FirstOrDefault(o => CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(o.CodeHash), Encoding.ASCII.GetBytes(Hash(o.Salt, a.Id, code))));
        if (match is null)
        {
            foreach (var o in live) o.WrongTries++;
            await db.SaveChangesAsync();
            var left = live.Max(o => (o.Source == OtpSource.Sms ? OtpMaxWrongTries : HeadOfficeCodeMaxWrongTries) - o.WrongTries);
            throw left switch
            {
                > 1 => new AdmissionRuleException("The OTP is wrong. {0} tries left.", left),
                1 => new AdmissionRuleException("The OTP is wrong. 1 try left."),
                _ => new AdmissionRuleException("The OTP is wrong and can no longer be used. Send a new OTP, or request one from head office."),
            };
        }
        if (match.Source == OtpSource.Sms && match.SentTo != parentMobile)
            throw new AdmissionRuleException("The OTP was sent to a different mobile number. Send a new OTP to the number entered.");
        match.UsedAt = now;
        foreach (var r in await db.OtpRequests.Where(r => r.AllotmentId == a.Id && r.Status == OtpRequestStatus.Open).ToListAsync())
            r.Status = OtpRequestStatus.Cancelled;
        return match.Source == OtpSource.Sms ? "ParentOtp" : "HeadOfficeCode";
    }

    /// <summary>
    /// Checks the admission details, then sends a 6-digit OTP by SMS to the parent's mobile.
    /// Returns the mobile number it was sent to, partly hidden.
    /// </summary>
    public async Task<string> SendAdmissionOtpAsync(int allotmentId, AdmitDetails d, AreaScope who, CancellationToken ct = default)
    {
        var (a, _, mobile, _) = await ValidateAsync(allotmentId, d, who);
        var now = Now;
        var sent = await db.AdmissionOtps.Where(o => o.AllotmentId == a.Id && o.Source == OtpSource.Sms && o.CreatedAt > now.AddDays(-1))
            .Select(o => o.CreatedAt).ToListAsync();
        if (sent.Count > 0 && now - sent.Max() < OtpResendAfter)
            throw new AdmissionRuleException("An OTP was just sent. Wait a minute before sending another.");
        if (sent.Count >= OtpMaxPerDay)
            throw new AdmissionRuleException("{0} OTPs have been sent for this student today. Request an OTP from head office.", OtpMaxPerDay);

        var (code, salt, hash) = NewCode(a.Id);
        var message = smsOptions.OtpMessage.Replace("{otp}", code).Replace("{student}", a.StudentName).Replace("{school}", a.Seat!.SchoolCode.ToString());
        try { await sms.SendAsync(mobile, message, ct); }
        catch (SmsException)
        {
            throw new AdmissionRuleException("The OTP SMS could not be sent. Try again in a few minutes, or request an OTP from head office.");
        }
        db.AdmissionOtps.Add(new AdmissionOtp
        {
            AllotmentId = a.Id, Source = OtpSource.Sms, CodeHash = hash, Salt = salt, SentTo = mobile,
            CreatedAt = now, ExpiresAt = now + OtpLifetime, CreatedBy = who.UserName,
        });
        db.Audit.Add(new AuditEntry
        {
            At = now, User = who.UserName, Action = "OtpSent", Entity = "Allotment", EntityId = a.AllotmentNo,
            SchoolCode = a.Seat.SchoolCode, Details = $"to {AreaScope.MaskMobile(mobile)}",
        });
        await db.SaveChangesAsync();
        return AreaScope.MaskMobile(mobile);
    }

    /// <summary>The school asks head office for a code because the parent's OTP did not work.</summary>
    public async Task<OtpRequest> RequestHeadOfficeCodeAsync(int allotmentId, string? note, AreaScope who)
    {
        var a = await LoadForChange(allotmentId, who);
        if (!who.IsSchool) throw new AdmissionRuleException("Only the school can request an OTP from head office.");
        RequireOpenRound(a, who);
        if (a.Status is not (AllotmentStatus.Allotted or AllotmentStatus.NotReported or AllotmentStatus.Declined))
            throw new AdmissionRuleException("This student is already admitted or has left.");
        var open = await db.OtpRequests.FirstOrDefaultAsync(r => r.AllotmentId == a.Id && r.Status == OtpRequestStatus.Open);
        if (open is not null) return open;
        var r = new OtpRequest
        {
            AllotmentId = a.Id, SchoolCode = a.Seat!.SchoolCode, RequestedAt = Now, RequestedBy = who.UserName,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim()[..Math.Min(note.Trim().Length, 300)], Status = OtpRequestStatus.Open,
        };
        db.OtpRequests.Add(r);
        db.Audit.Add(new AuditEntry
        {
            At = r.RequestedAt, User = who.UserName, Action = "OtpRequested", Entity = "Allotment", EntityId = a.AllotmentNo,
            SchoolCode = r.SchoolCode, Details = r.Note ?? "",
        });
        await db.SaveChangesAsync();
        return r;
    }

    /// <summary>Head office issues a one-time code for one student. The code is returned once and never stored in plain text.</summary>
    public async Task<string> IssueHeadOfficeCodeAsync(int allotmentId, string reason, AreaScope who)
    {
        if (!who.IsHeadOffice) throw new AdmissionRuleException("Only head office can issue an admission code.");
        if (string.IsNullOrWhiteSpace(reason)) throw new AdmissionRuleException("Enter the reason for issuing the code.");
        var a = await LoadForChange(allotmentId, who);
        if (a.Status is not (AllotmentStatus.Allotted or AllotmentStatus.NotReported or AllotmentStatus.Declined))
            throw new AdmissionRuleException("This student is already admitted or has left.");
        var now = Now;
        // Only one head office code is live at a time for a student.
        foreach (var old in await db.AdmissionOtps.Where(o => o.AllotmentId == a.Id && o.Source == OtpSource.HeadOffice && o.UsedAt == null).ToListAsync())
            old.ExpiresAt = now;
        var (code, salt, hash) = NewCode(a.Id);
        db.AdmissionOtps.Add(new AdmissionOtp
        {
            AllotmentId = a.Id, Source = OtpSource.HeadOffice, CodeHash = hash, Salt = salt, CreatedAt = now,
            ExpiresAt = now + HeadOfficeCodeLifetime, CreatedBy = who.UserName, Reason = reason.Trim()[..Math.Min(reason.Trim().Length, 300)],
        });
        foreach (var r in await db.OtpRequests.Where(r => r.AllotmentId == a.Id && r.Status == OtpRequestStatus.Open).ToListAsync())
        {
            r.Status = OtpRequestStatus.Issued; r.IssuedAt = now; r.IssuedBy = who.UserName;
        }
        db.Audit.Add(new AuditEntry
        {
            At = now, User = who.UserName, Action = "OtpIssuedByHeadOffice", Entity = "Allotment", EntityId = a.AllotmentNo,
            SchoolCode = a.Seat!.SchoolCode, Details = reason.Trim(),
        });
        await db.SaveChangesAsync();
        return code;
    }

    /// <summary>Hostel joining date and TC: the school can record these any time in the year, also after the round closes.</summary>
    public async Task UpdateFollowUpAsync(int allotmentId, FollowUp f, AreaScope who)
    {
        var a = await LoadForChange(allotmentId, who);
        if (a.Status != AllotmentStatus.Admitted) throw new AdmissionRuleException("Hostel and TC details can be recorded only for an admitted student.");
        if (f.HostelJoinedOn is { } h)
        {
            if (h > Today) throw new AdmissionRuleException("The hostel joining date cannot be in the future.");
            if (a.AdmittedOn is { } on && h < on) throw new AdmissionRuleException("The hostel joining date is before the admission date.");
        }
        var tc = string.IsNullOrWhiteSpace(f.TcNumber) ? null : f.TcNumber.Trim()[..Math.Min(f.TcNumber.Trim().Length, 40)];
        if (f.TcReceived && tc is null) throw new AdmissionRuleException("Enter the TC number.");
        var before = $"hostel {a.HostelJoinedOn:yyyy-MM-dd}, TC {(a.TcReceived ? a.TcNumber : "not received")}";
        a.HostelJoinedOn = f.HostelJoinedOn;
        a.TcReceived = f.TcReceived;
        a.TcNumber = f.TcReceived ? tc : null;
        var after = $"hostel {a.HostelJoinedOn:yyyy-MM-dd}, TC {(a.TcReceived ? a.TcNumber : "not received")}";
        a.UpdatedAt = Now; a.UpdatedBy = who.UserName;
        db.Audit.Add(new AuditEntry
        {
            At = a.UpdatedAt, User = who.UserName, Action = "FollowUpUpdated", Entity = "Allotment", EntityId = a.AllotmentNo,
            SchoolCode = a.Seat!.SchoolCode, Details = $"{before} → {after}",
        });
        await db.SaveChangesAsync();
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
        if (a.Status == AllotmentStatus.Upgraded)
            throw new AdmissionRuleException("This student moved to a higher option in a later round. Their record here cannot be changed.");
        if (a.Status == AllotmentStatus.Admitted && !who.IsHeadOffice)
            throw new AdmissionRuleException("This student is admitted. If they left the school, record that they left.");
        if (status == AllotmentStatus.Declined && string.IsNullOrWhiteSpace(reason))
            throw new AdmissionRuleException("Enter the reason the student declined.");
        if (status == AllotmentStatus.NotReported && who.IsSchool && string.IsNullOrWhiteSpace(reason))
            throw new AdmissionRuleException("Write what the school did to reach the parent before recording that the student did not report.");
        var before = Describe(a);
        a.Status = status;
        a.Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        a.AdmittedOn = null;
        // The parent is told, so a wrong entry by the school comes to light at once.
        ParentMessages.Queue(db, smsOptions, ParentSmsKind.NotJoined, a, Today, Now);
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
        int? keaId = a.KeaStudentId, specialId = a.SpecialApplicationId;
        if ((keaId is not null || specialId is not null) && !a.HoldsSeat && await db.Allotments.AnyAsync(x => x.Id != a.Id &&
                ((keaId != null && x.KeaStudentId == keaId) || (keaId == null && specialId != null && x.SpecialApplicationId == specialId)) &&
                (x.Status == AllotmentStatus.Allotted || x.Status == AllotmentStatus.Admitted)))
            throw new AdmissionRuleException("This student has a seat from another round. Correct that one instead.");
        var before = Describe(a);
        a.Status = AllotmentStatus.Allotted;
        a.AdmittedOn = null; a.LeftOn = null; a.Reason = null;
        await SaveChange(a, who, "Reset", before);
    }

    private static string Describe(Allotment a) =>
        $"{a.Status}" + (a.SatsId is null ? "" : $", SATS {a.SatsId}") + (a.AdmittedOn is null ? "" : $", admitted {a.AdmittedOn:yyyy-MM-dd}") +
        (a.LeftOn is null ? "" : $", left {a.LeftOn:yyyy-MM-dd}") + (a.Reason is null ? "" : $", reason: {a.Reason}");

    private async Task SaveChange(Allotment a, AreaScope who, string action, string before, string extra = "")
    {
        a.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        a.UpdatedBy = who.UserName;
        db.Audit.Add(new AuditEntry
        {
            At = a.UpdatedAt, User = who.UserName, Action = action, Entity = "Allotment", EntityId = a.AllotmentNo,
            SchoolCode = a.Seat!.SchoolCode, Details = $"{before} → {Describe(a)}{extra}",
        });
        await db.SaveChangesAsync();
    }
}
