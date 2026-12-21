using KreisAdmission.Core.Data;
using KreisAdmission.Core.Domain;
using KreisAdmission.Core.Import;
using KreisAdmission.Core.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace KreisAdmission.Tests;

/// <summary>Records SMS instead of sending them; can be told to fail.</summary>
public sealed class FakeSms : ISmsSender
{
    public List<(string Mobile, string Message)> Sent { get; } = [];
    public List<string?> Templates { get; } = [];
    public bool Fail { get; set; }
    public bool IsLive => true;
    public Task SendAsync(string mobile, string message, CancellationToken ct = default, string? templateId = null)
    {
        if (Fail) throw new SmsException("down");
        Sent.Add((mobile, message));
        Templates.Add(templateId);
        return Task.CompletedTask;
    }
    public string LastCode => Sent[^1].Message[..6];
}

public sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;
    public override DateTimeOffset GetUtcNow() => Now;
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}

/// <summary>A fresh in-memory SQLite database per test, with made-up schools and seats.</summary>
public sealed class TestDb : IDisposable
{
    public const string Year = "2027-28";
    private readonly SqliteConnection _conn;
    public AdmissionDb Db { get; }
    public FixedClock Clock { get; } = new(new DateTimeOffset(2027, 6, 10, 9, 0, 0, TimeSpan.Zero));
    public DateOnly Today => DateOnly.FromDateTime(Clock.Now.UtcDateTime);

    public static readonly AreaScope HeadOffice = new(Roles.HeadOffice, null, null, null, "ho");
    public static AreaScope School(int code) => new(Roles.School, code, null, null, $"school{code}");
    public static AreaScope District(string d) => new(Roles.District, null, d, null, $"dist-{d}");
    public static AreaScope Division(string d) => new(Roles.Division, null, null, d, $"div-{d}");

    public FakeSms Sms { get; } = new();
    public string UploadFolder { get; } = Path.Combine(Path.GetTempPath(), "kreis-test-uploads-" + Guid.NewGuid().ToString("N"));
    public StudentFiles Files => new(Db, Clock, new FileStoreOptions { Folder = UploadFolder });

    /// <summary>A tiny valid JPEG header followed by padding: enough for the type check.</summary>
    public static byte[] Jpeg(int size = 1000) { var b = new byte[size]; b[0] = 0xFF; b[1] = 0xD8; b[2] = 0xFF; return b; }
    public static byte[] Pdf(int size = 1000) { var b = new byte[size]; "%PDF-1.4"u8.CopyTo(b); return b; }

    public TestDb()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        Db = new AdmissionDb(new DbContextOptionsBuilder<AdmissionDb>().UseSqlite(_conn).Options);
        Db.Database.EnsureCreated();
    }

    public SmsOptions SmsOptions { get; } = new()
    {
        AllottedTemplateId = "T-ALLOT", AdmittedTemplateId = "T-ADMIT", NotJoinedTemplateId = "T-NOTJOIN", Helpline = "080-22223333",
    };
    public AdmissionService Service => new(Db, Clock, Sms, SmsOptions);
    public ParentMessages ParentMessages => new(Db, Clock, Sms, SmsOptions);
    public Reports Reports => new(Db, Clock);

    public void Dispose()
    {
        Db.Dispose();
        _conn.Dispose();
        if (Directory.Exists(UploadFolder)) Directory.Delete(UploadFolder, true);
    }

    /// <summary>
    /// School 101 (Bagalkote, Belagavi division, co-ed) and school 202 (Mysuru, Mysuru division, girls).
    /// Each has 4 seats: two regular, two special.
    /// </summary>
    public async Task SeedAsync()
    {
        var file = SeatMatrixImport.Parse(SeatSheet(SampleSeats), AbstractSheet(SampleSchools), Year);
        Assert.Empty(file.Errors);
        await SeatMatrixImport.SaveAsync(Db, file, Year, "ho");
    }

    public static readonly (int Code, string District, string Name, int Total)[] SampleSchools =
    [
        (101, "BAGALKOTE", "MUCHAKHANDI", 4),
        (202, "MYSURU", "HUNSUR", 4),
    ];

    public static readonly (int No, string Code, int School, string Type)[] SampleSeats =
    [
        (1, "2AM_REG_L", 101, "CO-EDU"), (2, "SCAF_REG_N", 101, "CO-EDU"), (3, "STMAL", 101, "CO-EDU"), (4, "GMFCL", 101, "CO-EDU"),
        (1, "C1F_REG_L", 202, "GIRLS"), (2, "C1F_REG_L", 202, "GIRLS"), (3, "SCBFEL", 202, "GIRLS"), (4, "3BFDN", 202, "GIRLS"),
    ];

    public static Sheet SeatSheet(IEnumerable<(int No, string Code, int School, string Type)> seats) => new()
    {
        Name = "seats",
        Headers = ["SL_NO", "STUDENT CATEGORY", "SC INTERNAL RESERVATION", "GENDER", "SEATS (SPL/ REGULAR)", "LOCAL/ NON LOCAL", "ALLOTTED CATEGORY", "SCHOOL CODE", "SCHOOL CATEGORY", "SCHOOL TYPE"],
        Rows = seats.Select((s, i) =>
        {
            var c = SeatCode.Parse(s.Code);
            return new SheetRow(i + 5, [s.No.ToString(), c.Category, c.ScInternal ?? "", c.Gender.ToString(),
                c.Group == SeatCode.Regular ? "_REG_" : c.Group, c.Locality.ToString(), s.Code, s.School.ToString(), "SC", s.Type]);
        }).ToList(),
    };

    public static Sheet AbstractSheet(IEnumerable<(int Code, string District, string Name, int Total)> schools) => new()
    {
        Name = "ABSTRACT",
        Headers = ["SL NO", "SCHOOL CODE", "DISTRICT", "TALUK", "SCHOOL CATEGORY", "SCHOOL TYPE", "SCHOOL NAME", "SCHOOL TYPE", "FEMALE SEATS", "MALE SEATS", "TOTAL SEATS"],
        Rows = schools.Select((s, i) => new SheetRow(i + 6,
            [(i + 1).ToString(), s.Code.ToString(), s.District, "TALUK", "SC", "MDRS", s.Name, "CO", "0", "0", s.Total.ToString()])).ToList(),
    };

    public static Sheet AllotmentSheet(params (string No, string Name, string Gender, int School, string Code, string? Sub)[] rows) => new()
    {
        Name = "allotment",
        Headers = ["ALLOTMENT NO", "STUDENT NAME", "GENDER", "SCHOOL CODE", "ALLOTTED CATEGORY", "SPECIAL SUB CATEGORY"],
        Rows = rows.Select((r, i) => new SheetRow(i + 2, [r.No, r.Name, r.Gender, r.School.ToString(), r.Code, r.Sub ?? ""])).ToList(),
    };

    /// <summary>Imports a round open from today for a week.</summary>
    public async Task<Round> ImportRoundAsync(params (string No, string Name, string Gender, int School, string Code, string? Sub)[] rows)
    {
        var file = AllotmentImport.Parse(AllotmentSheet(rows));
        await AllotmentImport.CheckAgainstDbAsync(Db, file, Year);
        Assert.Empty(file.Errors);
        return await AllotmentImport.SaveAsync(Db, file, Year, "", Today, Today.AddDays(7), "ho", "test.csv", Clock.Now.UtcDateTime);
    }

    public Task<Allotment> AllotmentAsync(string no) => Db.Allotments.Include(a => a.Seat).SingleAsync(a => a.AllotmentNo == no);

    public AdmitDetails GoodAdmission(string sats = "123456789") =>
        Profile(new(sats, Today, CasteCertificateChecked: true, IncomeCertificateChecked: true, SpecialCertificateChecked: true, ParentMobile: "98450 12345"));

    /// <summary>Fills the student profile, declaration included, leaving the core details as given.</summary>
    public AdmitDetails Profile(AdmitDetails d) => d with
    {
        DateOfBirth = Today.AddYears(-11), FatherName = "RAMAPPA", MotherName = "LAKSHMAMMA",
        GuardianName = "RAMAPPA", GuardianMobile = "9845054321", AddressLine = "Near temple", Village = "MUCHAKHANDI",
        Taluk = "BAGALKOTE", AddressDistrict = "BAGALKOTE", Pin = "587101", CasteCertificateNo = "RD0123456789",
        IncomeCertificateNo = "RD9876543210", AnnualIncome = 60000, Declaration = true,
    };

    public async Task UploadPhotoAsync(int allotmentId)
    {
        using var ms = new MemoryStream(Jpeg());
        await Files.SaveAsync(allotmentId, FileKind.Photo, ms, "photo.jpg", HeadOffice);
    }

    /// <summary>
    /// Admits the way the website does: photo uploaded, OTP sent to the parent, OTP entered.
    /// Head office (and a call that already carries an OTP) goes straight to the service.
    /// </summary>
    public async Task AdmitAsync(int allotmentId, AdmitDetails d, AreaScope who)
    {
        if (!await Db.StudentFiles.AnyAsync(f => f.AllotmentId == allotmentId && f.Kind == FileKind.Photo))
        {
            try { await UploadPhotoAsync(allotmentId); } catch (AdmissionRuleException) { /* the service will report it */ }
        }
        if (who.IsHeadOffice || d.Otp is not null) { await Service.AdmitAsync(allotmentId, d, who); return; }
        Clock.Now = Clock.Now.AddSeconds(61);   // past the resend wait
        await Service.SendAdmissionOtpAsync(allotmentId, d, who);
        await Service.AdmitAsync(allotmentId, d with { Otp = Sms.LastCode }, who);
    }
}
