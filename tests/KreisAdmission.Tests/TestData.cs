using KreisAdmission.Core.Data;
using KreisAdmission.Core.Domain;
using KreisAdmission.Core.Import;
using KreisAdmission.Core.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace KreisAdmission.Tests;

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

    public TestDb()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        Db = new AdmissionDb(new DbContextOptionsBuilder<AdmissionDb>().UseSqlite(_conn).Options);
        Db.Database.EnsureCreated();
    }

    public AdmissionService Service => new(Db, Clock);
    public Reports Reports => new(Db, Clock);

    public void Dispose()
    {
        Db.Dispose();
        _conn.Dispose();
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
        new(sats, Today, CasteCertificateChecked: true, IncomeCertificateChecked: true, SpecialCertificateChecked: true, ParentMobile: "98450 12345");
}
