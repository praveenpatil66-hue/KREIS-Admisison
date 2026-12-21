using KreisAdmission.Core.Data;
using KreisAdmission.Core.Domain;
using KreisAdmission.Core.Services;
using KreisAdmission.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KreisAdmission.Web.Pages.School.Print;

/// <summary>One seat of the school with the student holding it now (if any).</summary>
public sealed record SeatLine(Seat Seat, Allotment? Holder)
{
    public SeatState State => Holder is null ? SeatState.Vacant : Holder.Status == AllotmentStatus.Admitted ? SeatState.Admitted : SeatState.Allotted;
}

/// <summary>Shared by the printable school sheets: loads every seat of the school with its current student.</summary>
public abstract class SheetPage(AdmissionDb db, CurrentUser me, YearSetting years, TimeProvider clock, Text t) : SchoolPage(db, me, years)
{
    protected Text T => t;
    public List<SeatLine> Lines { get; private set; } = [];
    private Dictionary<int, int> _numbers = [];
    /// <summary>The seat's number within this school (1 to the school's seat count).</summary>
    public int No(Seat s) => _numbers[s.Id];
    public int TotalSeats => Lines.Count;
    public int Admitted => Lines.Count(l => l.State == SeatState.Admitted);
    public DateOnly Today => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);

    protected async Task<bool> LoadSheetAsync(bool withFiles = false)
    {
        if (!await LoadSchoolAsync()) return false;
        var q = Db.Seats.Where(s => s.Year == Year && s.SchoolCode == School.Code).Include(s => s.Allotments).ThenInclude(a => a.Round).AsQueryable();
        if (withFiles) q = q.Include(s => s.Allotments).ThenInclude(a => a.Files);
        var seats = await q.AsSplitQuery().OrderBy(s => s.MatrixNo).ToListAsync();
        Lines = seats.Select(s => new SeatLine(s, s.Allotments.Where(a => a.HoldsSeat).OrderBy(a => a.Id).FirstOrDefault())).ToList();
        _numbers = SeatNumbers.Number(seats.Select(s => (s.Id, s.SchoolCode, s.MatrixNo)));
        ViewData["Back"] = Link("/School/Reports");
        return true;
    }

    protected List<SeatFact> Facts() => Lines.Select(l => new SeatFact(l.Seat.Id, School.Code, School.Name, School.District, School.Division,
        l.Seat.ReportCategory, l.Seat.Gender, l.Seat.Locality, l.Seat.Group, l.Seat.OriginalGroup, l.State, l.Holder?.SubGroup, l.Holder?.RoundId, 0, 0)).ToList();

    protected string FileName(string what) => $"{what}-{School.Code}-{Year}.xlsx";

    public string ConvertedNote(Seat s) => s.OriginalCode is { } was
        ? t.F("Converted from {0} ({1}) to {2} on {3:dd-MM-yyyy}", was, t.SeatMeaning(was), s.Code, s.ConvertedAt)
        : "";
}

public class ListModel(AdmissionDb db, CurrentUser me, YearSetting years, TimeProvider clock, Text t) : SheetPage(db, me, years, clock, t)
{
    public List<SeatLine> Students => Lines.Where(l => l.State == SeatState.Admitted).ToList();

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await LoadSheetAsync()) return NotFound();
        ViewData["Excel"] = Link("/School/Print/List", new { handler = "Excel" });
        return Page();
    }

    public async Task<IActionResult> OnGetExcelAsync()
    {
        if (!await LoadSheetAsync()) return NotFound();
        return Excel.File($"{T["Admitted students"]} · {School.Code} {School.Name} · {Year}",
            [T["Seat no."], T["Seat tag"], T["Seat meaning"], T["Allotment no."], T["Student"], T["Gender"], T["SATS ID"], T["Date of birth"],
             T["Father's name"], T["Mother's name"], T["Parent's mobile number"], T["Guardian's name"], T["Guardian's mobile number"],
             T["Address"], T["PIN code"], T["Caste certificate (RD) no."], T["Income certificate no."], T["Annual family income (₹)"],
             T["Admitted on"], T["Round"], T["Joined the hostel on"], T["TC number"]],
            Students.Select(l => l.Holder!).Select(a => new object?[]
            {
                No(a.Seat!), a.Seat!.Code.ToString(), T.SeatMeaning(a.Seat!.Code), a.AllotmentNo, a.StudentName, T.Gender(a.Gender), a.SatsId, a.DateOfBirth,
                a.FatherName, a.MotherName, a.ParentMobile, a.GuardianName, a.GuardianMobile,
                string.Join(", ", new[] { a.AddressLine, a.Village, a.Taluk, a.AddressDistrict }.Where(x => !string.IsNullOrEmpty(x))), a.Pin,
                a.CasteCertificateNo, a.IncomeCertificateNo, a.AnnualIncome, a.AdmittedOn, a.Round?.Name, a.HostelJoinedOn, a.TcReceived ? a.TcNumber : null,
            }), FileName("admitted"));
    }
}

public class VacanciesModel(AdmissionDb db, CurrentUser me, YearSetting years, TimeProvider clock, Text t) : SheetPage(db, me, years, clock, t)
{
    public List<SeatKindRow> Kinds { get; private set; } = [];
    public List<SeatLine> Vacant => Lines.Where(l => l.State == SeatState.Vacant).ToList();

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await LoadSheetAsync()) return NotFound();
        Kinds = KreisAdmission.Core.Services.Reports.ByKind(Facts()).Where(k => k.Vacant > 0 || k.Allotted > 0).ToList();
        ViewData["Excel"] = Link("/School/Print/Vacancies", new { handler = "Excel" });
        return Page();
    }

    public async Task<IActionResult> OnGetExcelAsync()
    {
        if (!await LoadSheetAsync()) return NotFound();
        return Excel.File($"{T["Vacant seats"]} · {School.Code} {School.Name} · {Year}",
            [T["Seat no."], T["Seat tag"], T["Category"], T["Gender"], T["Local"], T["Seat type"], T["Converted"]],
            Vacant.Select(l => new object?[] { No(l.Seat), l.Seat.Code.ToString(), l.Seat.ReportCategory, T.SeatGender(l.Seat.Gender),
                T.Locality(l.Seat.Locality), T.Group(l.Seat.Group), ConvertedNote(l.Seat) }), FileName("vacant-seats"));
    }
}

public class RegisterModel(AdmissionDb db, CurrentUser me, YearSetting years, TimeProvider clock, Text t) : SheetPage(db, me, years, clock, t)
{
    public async Task<IActionResult> OnGetAsync()
    {
        if (!await LoadSheetAsync()) return NotFound();
        ViewData["Excel"] = Link("/School/Print/Register", new { handler = "Excel" });
        return Page();
    }

    public async Task<IActionResult> OnGetExcelAsync()
    {
        if (!await LoadSheetAsync()) return NotFound();
        return Excel.File($"{T["Seat register"]} · {School.Code} {School.Name} · {Year}",
            [T["Seat no."], T["Seat tag"], T["Seat meaning"], T["Allotment no."], T["Student"], T["Status"], T["Converted"]],
            Lines.Select(l => new object?[] { No(l.Seat), l.Seat.Code.ToString(), T.SeatMeaning(l.Seat.Code), l.Holder?.AllotmentNo,
                l.Holder?.StudentName, l.Holder is null ? T["Vacant"] : T.Status(l.Holder.Status), ConvertedNote(l.Seat) }), FileName("seat-register"));
    }
}

public class SlipModel(AdmissionDb db, CurrentUser me, YearSetting years, TimeProvider clock, Text t) : SheetPage(db, me, years, clock, t)
{
    [BindProperty(SupportsGet = true)] public int? Id { get; set; }
    public List<SeatLine> Slips { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await LoadSheetAsync(withFiles: true)) return NotFound();
        Slips = Lines.Where(l => l.State == SeatState.Admitted && (Id is null || l.Holder!.Id == Id)).ToList();
        if (Id is not null && Slips.Count == 0) return NotFound();
        if (Id is not null) ViewData["Back"] = Link("/School/Student", new { id = Id });
        return Page();
    }

    public IEnumerable<FileKind> Checked(Allotment a)
    {
        if (a.Seat!.Category != "GM") yield return FileKind.CasteCertificate;
        yield return FileKind.IncomeCertificate;
        if (a.Seat.Group != SeatCode.Regular) yield return FileKind.SpecialCertificate;
    }
}
