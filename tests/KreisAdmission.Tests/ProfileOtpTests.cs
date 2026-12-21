using KreisAdmission.Core.Domain;
using KreisAdmission.Core.Services;
using Microsoft.EntityFrameworkCore;

namespace KreisAdmission.Tests;

public class StudentProfileTests
{
    private static async Task<TestDb> WithRoundAsync()
    {
        var t = new TestDb();
        await t.SeedAsync();
        await t.ImportRoundAsync(
            ("A1", "ANITHA", "F", 202, "C1F_REG_L", null),
            ("A2", "BHAVYA", "F", 202, "SCBFEL", "E1"),
            ("A4", "GOWRI", "F", 101, "GMFCL", "C2"));
        return t;
    }

    public static TheoryData<string, string> MissingDetails => new()
    {
        { "dob", "date of birth" }, { "father", "father's name" }, { "mother", "mother's name" },
        { "guardian", "guardian's name" }, { "guardianMobile", "guardian's 10-digit mobile" },
        { "address", "house / street" }, { "village", "village or town" }, { "taluk", "taluk" },
        { "district", "district of the address" }, { "pin", "6-digit PIN" }, { "casteNo", "caste certificate (RD) number" },
        { "incomeNo", "income certificate number" }, { "income", "annual family income" }, { "declaration", "Tick the declaration" },
    };

    [Theory]
    [MemberData(nameof(MissingDetails))]
    public async Task Every_required_detail_is_checked(string field, string expected)
    {
        using var t = await WithRoundAsync();
        var a = await t.AllotmentAsync("A1");
        await t.UploadPhotoAsync(a.Id);
        var d = t.GoodAdmission();
        d = field switch
        {
            "dob" => d with { DateOfBirth = null }, "father" => d with { FatherName = " " }, "mother" => d with { MotherName = null },
            "guardian" => d with { GuardianName = "" }, "guardianMobile" => d with { GuardianMobile = "12345" },
            "address" => d with { AddressLine = null }, "village" => d with { Village = null }, "taluk" => d with { Taluk = null },
            "district" => d with { AddressDistrict = null }, "pin" => d with { Pin = "58710" }, "casteNo" => d with { CasteCertificateNo = null },
            "incomeNo" => d with { IncomeCertificateNo = null }, "income" => d with { AnnualIncome = -1 }, "declaration" => d with { Declaration = false },
            _ => throw new ArgumentException(field),
        };
        var ex = await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.SendAdmissionOtpAsync(a.Id, d, TestDb.School(202)));
        Assert.Contains(expected, ex.Message);
        Assert.Empty(t.Sms.Sent);
    }

    [Fact]
    public async Task Impossible_dates_of_birth_are_refused_but_no_age_limit_is_applied()
    {
        using var t = await WithRoundAsync();
        var a = await t.AllotmentAsync("A1");
        await t.UploadPhotoAsync(a.Id);
        var school = TestDb.School(202);
        await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.SendAdmissionOtpAsync(a.Id, t.GoodAdmission() with { DateOfBirth = t.Today.AddDays(1) }, school));
        var ex = await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.SendAdmissionOtpAsync(a.Id, t.GoodAdmission() with { DateOfBirth = t.Today.AddYears(-2) }, school));
        Assert.Contains("2 years old", ex.Message);
        await t.Service.SendAdmissionOtpAsync(a.Id, t.GoodAdmission() with { DateOfBirth = t.Today.AddYears(-15) }, school);
    }

    [Fact]
    public async Task GM_students_need_no_caste_certificate_number()
    {
        using var t = await WithRoundAsync();
        var gm = await t.AllotmentAsync("A4");
        await t.AdmitAsync(gm.Id, t.GoodAdmission() with { CasteCertificateChecked = false, CasteCertificateNo = null }, TestDb.School(101));
        Assert.Equal(AllotmentStatus.Admitted, (await t.AllotmentAsync("A4")).Status);
    }

    [Fact]
    public async Task The_photo_is_required_and_everything_is_saved()
    {
        using var t = await WithRoundAsync();
        var a = await t.AllotmentAsync("A1");
        var ex = await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.SendAdmissionOtpAsync(a.Id, t.GoodAdmission(), TestDb.School(202)));
        Assert.Contains("photo", ex.Message);

        await t.AdmitAsync(a.Id, t.GoodAdmission() with { GuardianMobile = "+91 94800 11111" }, TestDb.School(202));
        a = await t.AllotmentAsync("A1");
        Assert.Equal(("RAMAPPA", "LAKSHMAMMA", "9480011111", "587101", 60000L), (a.FatherName, a.MotherName, a.GuardianMobile, a.Pin, a.AnnualIncome!.Value));
        Assert.True(a.DeclarationConfirmed);
        Assert.Equal("ParentOtp", a.ConfirmedBy);
    }

    [Fact]
    public async Task Hostel_and_TC_can_be_recorded_after_the_round_closes()
    {
        using var t = await WithRoundAsync();
        var a = await t.AllotmentAsync("A1");
        await t.AdmitAsync(a.Id, t.GoodAdmission(), TestDb.School(202));
        var round = await t.Db.Rounds.SingleAsync();
        round.ClosedByHeadOffice = true;
        await t.Db.SaveChangesAsync();

        // The admission itself is locked...
        await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.MarkNotReportedAsync(a.Id, null, TestDb.School(202)));
        // ...but follow-up details are not.
        await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.UpdateFollowUpAsync(a.Id, new FollowUp(t.Today.AddDays(-1), false, null), TestDb.School(202)));
        await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.UpdateFollowUpAsync(a.Id, new FollowUp(null, true, " "), TestDb.School(202)));
        await t.Service.UpdateFollowUpAsync(a.Id, new FollowUp(t.Today, true, "TC/45/2027"), TestDb.School(202));
        a = await t.AllotmentAsync("A1");
        Assert.Equal((t.Today, true, "TC/45/2027"), (a.HostelJoinedOn!.Value, a.TcReceived, a.TcNumber!));
        await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.UpdateFollowUpAsync(a.Id, new FollowUp(t.Today, false, null), TestDb.District("MYSURU")));
    }

    [Fact]
    public async Task A_school_cannot_admit_more_students_than_its_seats()
    {
        using var t = new TestDb();
        await t.SeedAsync();
        // School 202 has 4 seats; the allotment import refuses a fifth student...
        var file = AllotmentImport.Parse(TestDb.AllotmentSheet(
            ("B1", "A", "F", 202, "C1F_REG_L", null), ("B2", "B", "F", 202, "C1F_REG_L", null),
            ("B3", "C", "F", 202, "SCBFEL", "E1"), ("B4", "D", "F", 202, "3BFDN", "D1"), ("B5", "E", "F", 202, "C1F_REG_L", null)));
        await AllotmentImport.CheckAgainstDbAsync(t.Db, file, TestDb.Year);
        Assert.Contains(file.Errors, e => e.Message.Contains("school 202 has 2 vacant C1F_REG_L seat(s) but 3 students"));

        // ...and a student who did not join cannot be admitted again once the seat went to someone else.
        await t.ImportRoundAsync(("B1", "A", "F", 202, "C1F_REG_L", null), ("B2", "B", "F", 202, "C1F_REG_L", null));
        var b1 = await t.AllotmentAsync("B1");
        await t.UploadPhotoAsync(b1.Id);
        await t.Service.MarkNotReportedAsync(b1.Id, "Parent not reached by phone", TestDb.School(202));
        await t.ImportRoundAsync(("B9", "Z", "F", 202, "C1F_REG_L", null));
        var ex = await Assert.ThrowsAsync<AdmissionRuleException>(() => t.AdmitAsync(b1.Id, t.GoodAdmission(), TestDb.School(202)));
        Assert.Contains("given to another student", ex.Message);
        Assert.True(await t.Db.Allotments.CountAsync(x => x.Seat!.SchoolCode == 202 && (x.Status == AllotmentStatus.Allotted || x.Status == AllotmentStatus.Admitted)) <= 4);
    }
}

public class StudentFileTests
{
    private static async Task<(TestDb T, Allotment A)> SetupAsync()
    {
        var t = new TestDb();
        await t.SeedAsync();
        await t.ImportRoundAsync(("A1", "ANITHA", "F", 202, "C1F_REG_L", null));
        return (t, await t.AllotmentAsync("A1"));
    }

    [Fact]
    public async Task Files_are_checked_by_content_and_size()
    {
        var (t, a) = await SetupAsync();
        using var _ = t;
        var school = TestDb.School(202);
        async Task<string> Fails(FileKind kind, byte[] bytes, string name)
        {
            using var ms = new MemoryStream(bytes);
            return (await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Files.SaveAsync(a.Id, kind, ms, name, school))).Message;
        }
        Assert.Contains("JPG or PNG", await Fails(FileKind.Photo, "not a picture"u8.ToArray(), "photo.jpg"));   // renamed text file
        Assert.Contains("JPG or PNG", await Fails(FileKind.Photo, TestDb.Pdf(), "photo.pdf"));
        Assert.Contains("500 KB", await Fails(FileKind.Photo, TestDb.Jpeg(600 * 1024), "big.jpg"));
        Assert.Contains("2 MB", await Fails(FileKind.TransferCertificate, TestDb.Pdf(3 * 1024 * 1024), "tc.pdf"));

        using (var ms = new MemoryStream(TestDb.Pdf())) await t.Files.SaveAsync(a.Id, FileKind.TransferCertificate, ms, "tc.pdf", school);
        using (var ms = new MemoryStream(TestDb.Jpeg(2000))) await t.Files.SaveAsync(a.Id, FileKind.TransferCertificate, ms, "tc-again.jpg", school);
        var f = await t.Db.StudentFiles.SingleAsync();
        Assert.Equal(("image/jpeg", 2000L, "tc-again.jpg"), (f.ContentType, f.Size, f.FileName));
        Assert.Single(Directory.GetFiles(t.UploadFolder, "*", SearchOption.AllDirectories));   // the replaced file was removed
    }

    [Fact]
    public async Task Only_the_school_and_head_office_can_open_files()
    {
        var (t, a) = await SetupAsync();
        using var _ = t;
        await t.UploadPhotoAsync(a.Id);
        var mine = await t.Files.OpenAsync(a.Id, FileKind.Photo, TestDb.School(202));
        Assert.NotNull(mine); mine!.Value.Content.Dispose();
        var ho = await t.Files.OpenAsync(a.Id, FileKind.Photo, TestDb.HeadOffice);
        Assert.NotNull(ho); ho!.Value.Content.Dispose();
        await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Files.OpenAsync(a.Id, FileKind.Photo, TestDb.School(101)));
        await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Files.OpenAsync(a.Id, FileKind.Photo, TestDb.District("MYSURU")));
        Assert.Equal(2, await t.Db.Audit.CountAsync(x => x.Action == "FileOpened"));
    }
}

public class AdmissionOtpTests
{
    private static async Task<(TestDb T, Allotment A)> ReadyAsync()
    {
        var t = new TestDb();
        await t.SeedAsync();
        await t.ImportRoundAsync(("A1", "ANITHA", "F", 202, "C1F_REG_L", null), ("A2", "BHAVYA", "F", 202, "C1F_REG_L", null));
        var a = await t.AllotmentAsync("A1");
        await t.UploadPhotoAsync(a.Id);
        return (t, a);
    }

    [Fact]
    public async Task A_school_cannot_admit_without_the_parents_OTP()
    {
        var (t, a) = await ReadyAsync();
        using var _ = t;
        var school = TestDb.School(202);
        await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.AdmitAsync(a.Id, t.GoodAdmission(), school));
        await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.AdmitAsync(a.Id, t.GoodAdmission() with { Otp = "123456" }, school));

        var masked = await t.Service.SendAdmissionOtpAsync(a.Id, t.GoodAdmission(), school);
        Assert.Equal("••••••2345", masked);
        Assert.Equal("9845012345", t.Sms.Sent.Single().Mobile);
        Assert.Contains("ANITHA", t.Sms.Sent.Single().Message);
        Assert.DoesNotContain(t.Sms.LastCode, (await t.Db.AdmissionOtps.SingleAsync()).CodeHash);   // only a hash is kept

        await t.Service.AdmitAsync(a.Id, t.GoodAdmission() with { Otp = t.Sms.LastCode }, school);
        Assert.Equal(AllotmentStatus.Admitted, (await t.AllotmentAsync("A1")).Status);
    }

    [Fact]
    public async Task Three_wrong_tries_or_ten_minutes_end_an_OTP()
    {
        var (t, a) = await ReadyAsync();
        using var _ = t;
        var school = TestDb.School(202);
        await t.Service.SendAdmissionOtpAsync(a.Id, t.GoodAdmission(), school);
        var good = t.Sms.LastCode;
        var wrong = good == "000000" ? "111111" : "000000";
        var ex = await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.AdmitAsync(a.Id, t.GoodAdmission() with { Otp = wrong }, school));
        Assert.Contains("2 tries left", ex.Message);
        await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.AdmitAsync(a.Id, t.GoodAdmission() with { Otp = wrong }, school));
        await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.AdmitAsync(a.Id, t.GoodAdmission() with { Otp = wrong }, school));
        ex = await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.AdmitAsync(a.Id, t.GoodAdmission() with { Otp = good }, school));
        Assert.Contains("no valid OTP", ex.Message);

        t.Clock.Now = t.Clock.Now.AddMinutes(1);
        await t.Service.SendAdmissionOtpAsync(a.Id, t.GoodAdmission(), school);
        t.Clock.Now = t.Clock.Now.AddMinutes(11);
        ex = await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.AdmitAsync(a.Id, t.GoodAdmission() with { Otp = t.Sms.LastCode }, school));
        Assert.Contains("no valid OTP", ex.Message);
    }

    [Fact]
    public async Task OTPs_are_limited_and_tied_to_the_mobile_they_went_to()
    {
        var (t, a) = await ReadyAsync();
        using var _ = t;
        var school = TestDb.School(202);
        await t.Service.SendAdmissionOtpAsync(a.Id, t.GoodAdmission(), school);
        var ex = await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.SendAdmissionOtpAsync(a.Id, t.GoodAdmission(), school));
        Assert.Contains("Wait a minute", ex.Message);

        var otherNumber = t.GoodAdmission() with { ParentMobile = "9900099000", Otp = t.Sms.LastCode };
        ex = await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.AdmitAsync(a.Id, otherNumber, school));
        Assert.Contains("different mobile", ex.Message);

        for (var i = 0; i < 4; i++) { t.Clock.Now = t.Clock.Now.AddMinutes(2); await t.Service.SendAdmissionOtpAsync(a.Id, t.GoodAdmission(), school); }
        t.Clock.Now = t.Clock.Now.AddMinutes(2);
        ex = await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.SendAdmissionOtpAsync(a.Id, t.GoodAdmission(), school));
        Assert.Contains("Request an OTP from head office", ex.Message);
    }

    [Fact]
    public async Task When_SMS_fails_head_office_issues_a_one_time_code_for_that_student_only()
    {
        var (t, a) = await ReadyAsync();
        using var _ = t;
        var school = TestDb.School(202);
        t.Sms.Fail = true;
        var ex = await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.SendAdmissionOtpAsync(a.Id, t.GoodAdmission(), school));
        Assert.Contains("request an OTP from head office", ex.Message);
        Assert.Empty(await t.Db.AdmissionOtps.ToListAsync());

        var request = await t.Service.RequestHeadOfficeCodeAsync(a.Id, "Parent's phone has no signal", school);
        Assert.Equal(request.Id, (await t.Service.RequestHeadOfficeCodeAsync(a.Id, null, school)).Id);   // no duplicate requests
        await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.IssueHeadOfficeCodeAsync(a.Id, "x", school));
        await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.IssueHeadOfficeCodeAsync(a.Id, " ", TestDb.HeadOffice));
        var code = await t.Service.IssueHeadOfficeCodeAsync(a.Id, "Phoned the principal; SMS not reaching", TestDb.HeadOffice);
        Assert.Equal(OtpRequestStatus.Issued, (await t.Db.OtpRequests.SingleAsync()).Status);

        // Not valid for another student.
        var other = await t.AllotmentAsync("A2");
        await t.UploadPhotoAsync(other.Id);
        await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.AdmitAsync(other.Id, t.GoodAdmission("222222222") with { Otp = code }, school));

        await t.Service.AdmitAsync(a.Id, t.GoodAdmission() with { Otp = code }, school);
        Assert.Equal("HeadOfficeCode", (await t.AllotmentAsync("A1")).ConfirmedBy);
        Assert.Contains(await t.Db.Audit.ToListAsync(), x => x.Action == "OtpIssuedByHeadOffice" && x.Details.Contains("SMS not reaching"));

        // Used once only.
        await t.Service.ResetAsync(a.Id, TestDb.HeadOffice);
        await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.AdmitAsync(a.Id, t.GoodAdmission() with { Otp = code }, school));
    }

    [Fact]
    public async Task Head_office_can_admit_without_an_OTP()
    {
        var (t, a) = await ReadyAsync();
        using var _ = t;
        await t.Service.AdmitAsync(a.Id, t.GoodAdmission(), TestDb.HeadOffice);
        Assert.Equal("HeadOffice", (await t.AllotmentAsync("A1")).ConfirmedBy);
    }
}

public class ConversionHistoryTests
{
    [Fact]
    public async Task Each_converted_seat_shows_its_tag_before_and_after()
    {
        using var t = new TestDb();
        await t.SeedAsync();
        await t.ImportRoundAsync(("A2", "BHAVYA", "F", 202, "SCBFEL", "E1"));
        // Special seats converted to regular in an earlier year (before GO 27-04-2026 stopped it): the report still shows them.
        var at = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
        var held = await t.Db.Allotments.Select(a => a.SeatId).ToListAsync();
        foreach (var s in await t.Db.Seats.Where(s => s.Year == TestDb.Year && s.Group != SeatCode.Regular && !held.Contains(s.Id)).ToListAsync())
        {
            s.Group = SeatCode.Regular; s.ConvertedAt = at; s.ConvertedBy = "admin"; s.ConvertedAfterRound = 1;
        }
        await t.Db.SaveChangesAsync();

        var rows = await t.Reports.ConversionsAsync(TestDb.Year, TestDb.HeadOffice);
        // Vacant special seats: 101 STMAL (no. 3), 101 GMFCL (no. 4), 202 3BFDN (no. 4). 202 SCBFEL is held, so not converted.
        Assert.Equal(["101/3 STMAL → STM_REG_L", "101/4 GMFCL → GMF_REG_L", "202/4 3BFDN → 3BF_REG_N"],
            rows.Select(r => $"{r.SchoolCode}/{r.SeatNo} {r.From} → {r.To}").ToArray());
        Assert.All(rows, r => Assert.Equal((int?)1, r.AfterRound));
        Assert.Single(await t.Reports.ConversionsAsync(TestDb.Year, TestDb.District("MYSURU")));
        Assert.Equal(2, (await t.Reports.ConversionsAsync(TestDb.Year, TestDb.HeadOffice, school: 101)).Count);
    }
}

public class SeatNumberTests
{
    [Fact]
    public void Seats_are_numbered_within_each_school_in_matrix_order()
    {
        var n = SeatNumbers.Number([(10, 268, 9160), (11, 268, 9159), (12, 269, 9210), (13, 268, 9161)]);
        Assert.Equal(1, n[11]);
        Assert.Equal(2, n[10]);
        Assert.Equal(3, n[13]);
        Assert.Equal(1, n[12]);
    }
}

