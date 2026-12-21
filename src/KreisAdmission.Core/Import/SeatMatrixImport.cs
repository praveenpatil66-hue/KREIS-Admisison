using ClosedXML.Excel;
using KreisAdmission.Core.Data;
using KreisAdmission.Core.Domain;
using Microsoft.EntityFrameworkCore;

namespace KreisAdmission.Core.Import;

public sealed class SeatMatrixFile
{
    public List<School> Schools { get; } = [];
    public List<Seat> Seats { get; } = [];
    public List<ImportError> Errors { get; } = [];
    public bool Ok => Errors.Count == 0;
}

/// <summary>
/// Reads the KREIS "6th entrance seat matrix" workbook: the seat sheet (one row per seat)
/// and the ABSTRACT sheet (one row per school with name, district, taluk and seat totals).
/// </summary>
public static class SeatMatrixImport
{
    public static readonly string[] SeatHeaders = ["SL_NO", "STUDENT CATEGORY", "GENDER", "LOCAL/ NON LOCAL", "ALLOTTED CATEGORY", "SCHOOL CODE"];
    public static readonly string[] AbstractHeaders = ["SCHOOL CODE", "DISTRICT", "TALUK", "SCHOOL NAME", "TOTAL SEATS"];

    public static SeatMatrixFile Read(Stream excel, string year)
    {
        using var wb = new XLWorkbook(excel);
        Sheet? seats = null, abs = null;
        foreach (var ws in wb.Worksheets)
        {
            seats ??= Sheet.FromWorksheet(ws, SeatHeaders);
            abs ??= Sheet.FromWorksheet(ws, AbstractHeaders);
        }
        var file = new SeatMatrixFile();
        if (seats is null) file.Errors.Add(new(0, "No sheet with the seat columns (SL_NO, STUDENT CATEGORY, GENDER, LOCAL/ NON LOCAL, ALLOTTED CATEGORY, SCHOOL CODE) was found."));
        if (abs is null) file.Errors.Add(new(0, "No ABSTRACT sheet with SCHOOL CODE, DISTRICT, TALUK, SCHOOL NAME and TOTAL SEATS was found."));
        if (seats is null || abs is null) return file;
        return Parse(seats, abs, year);
    }

    public static SeatMatrixFile Parse(Sheet seats, Sheet abs, string year)
    {
        var file = new SeatMatrixFile();
        ReadSchools(abs, file, out var expectedTotals);
        var schools = file.Schools.ToDictionary(s => s.Code);

        int cSl = seats.Col("SL_NO"), cCat = seats.Col("STUDENT CATEGORY"), cSc = seats.Col("SC INTERNAL RESERVATION"),
            cGen = seats.Col("GENDER"), cGrp = seats.Col("SEATS (SPL/ REGULAR)"), cLoc = seats.Col("LOCAL/ NON LOCAL"),
            cCode = seats.Col("ALLOTTED CATEGORY"), cSchool = seats.Col("SCHOOL CODE"),
            cSchCat = seats.Col("SCHOOL CATEGORY"), cType = seats.Col("SCHOOL TYPE");

        var seenNo = new HashSet<(int, int)>();
        foreach (var row in seats.Rows)
        {
            var schoolCode = row.Int(cSchool);
            if (schoolCode is null) { file.Errors.Add(new(row.RowNumber, $"School code '{row[cSchool]}' is not a number.")); continue; }
            if (!schools.TryGetValue(schoolCode.Value, out var school))
            {
                file.Errors.Add(new(row.RowNumber, $"School {schoolCode} has seats but is not in the ABSTRACT sheet."));
                continue;
            }
            if (!SeatCode.TryParse(row[cCode], out var code))
            {
                file.Errors.Add(new(row.RowNumber, $"Seat code '{row[cCode]}' is not valid."));
                continue;
            }
            // The separate columns must agree with the combined code.
            var group = row[cGrp].Trim().ToUpperInvariant().Replace("_", "");
            if (row[cCat].ToUpperInvariant() != code.Category
                || row[cGen].ToUpperInvariant() != code.Gender.ToString()
                || row[cLoc].ToUpperInvariant() != code.Locality.ToString()
                || (group.Length > 0 && group != code.Group)
                || (cSc >= 0 && (row[cSc].ToUpperInvariant() is var sc) && (sc.Length == 0 ? null : sc) != code.ScInternal))
            {
                file.Errors.Add(new(row.RowNumber, $"Columns do not match seat code {code}."));
                continue;
            }
            var no = row.Int(cSl) ?? row.RowNumber;
            if (!seenNo.Add((school.Code, no)))
            {
                file.Errors.Add(new(row.RowNumber, $"Serial number {no} appears twice for school {school.Code}."));
                continue;
            }
            if (cSchCat >= 0 && school.SchoolCategory.Length == 0) school.SchoolCategory = row[cSchCat].ToUpperInvariant();
            if (cType >= 0 && row[cType].Length > 0) school.Type = row[cType].ToUpperInvariant();
            if (school.Type == "BOYS" && code.Gender == 'F' || school.Type == "GIRLS" && code.Gender == 'M')
                file.Errors.Add(new(row.RowNumber, $"A {(code.Gender == 'F' ? "girls'" : "boys'")} seat in a {school.Type.ToLowerInvariant()} school ({school.Code})."));

            file.Seats.Add(new Seat
            {
                Year = year, SchoolCode = school.Code, MatrixNo = no,
                Category = code.Category, ScInternal = code.ScInternal, Gender = code.Gender,
                Group = code.Group, OriginalGroup = code.Group, Locality = code.Locality,
                OriginalCategory = code.Category, OriginalScInternal = code.ScInternal, OriginalGender = code.Gender,
            });
        }

        foreach (var school in file.Schools)
        {
            var count = file.Seats.Count(s => s.SchoolCode == school.Code);
            if (expectedTotals.TryGetValue(school.Code, out var total) && total != count)
                file.Errors.Add(new(0, $"School {school.Code} {school.Name}: ABSTRACT says {total} seats but the seat sheet has {count}."));
        }
        return file;
    }

    private static void ReadSchools(Sheet abs, SeatMatrixFile file, out Dictionary<int, int> totals)
    {
        totals = [];
        int cCode = abs.Col("SCHOOL CODE"), cDist = abs.Col("DISTRICT"), cTaluk = abs.Col("TALUK"),
            cName = abs.Col("SCHOOL NAME"), cCat = abs.Col("SCHOOL CATEGORY"), cScheme = abs.Col("SCHOOL TYPE"),
            cTotal = abs.Col("TOTAL SEATS");
        foreach (var row in abs.Rows)
        {
            var code = row.Int(cCode);
            if (code is null) continue; // sub-header or total rows
            var district = Divisions.NormaliseDistrict(row[cDist]);
            if (!Divisions.DistrictToDivision.TryGetValue(district, out var division))
            {
                file.Errors.Add(new(row.RowNumber, $"District '{row[cDist]}' of school {code} is not a known district."));
                continue;
            }
            if (file.Schools.Any(s => s.Code == code))
            {
                file.Errors.Add(new(row.RowNumber, $"School {code} is listed twice in the ABSTRACT sheet."));
                continue;
            }
            file.Schools.Add(new School
            {
                Code = code.Value,
                Name = row[cName],
                District = district,
                Division = division,
                Taluk = row[cTaluk].ToUpperInvariant(),
                SchoolCategory = row[cCat].ToUpperInvariant(),
                Scheme = row[cScheme].ToUpperInvariant(),
            });
            if (row.Int(cTotal) is { } t) totals[code.Value] = t;
        }
    }

    /// <summary>
    /// Saves a checked seat matrix for a year. Schools are added or updated. A school's seats are
    /// replaced only while none of its seats has an allotment; a school that already has allotments
    /// keeps its seats, and is reported back as skipped.
    /// </summary>
    public static async Task<SaveResult> SaveAsync(AdmissionDb db, SeatMatrixFile file, string year, string user)
    {
        if (!file.Ok) throw new InvalidOperationException("The seat matrix has errors and cannot be saved.");
        var result = new SaveResult();
        await using var tx = await db.Database.BeginTransactionAsync();

        var existing = await db.Schools.ToDictionaryAsync(s => s.Code);
        var withAllotments = (await db.Allotments.Where(a => a.Year == year)
            .Select(a => a.Seat!.SchoolCode).Distinct().ToListAsync()).ToHashSet();

        foreach (var school in file.Schools)
        {
            if (existing.TryGetValue(school.Code, out var s))
            {
                s.Name = school.Name; s.District = school.District; s.Division = school.Division;
                s.Taluk = school.Taluk; s.SchoolCategory = school.SchoolCategory; s.Scheme = school.Scheme; s.Type = school.Type;
            }
            else
            {
                db.Schools.Add(school);
                result.SchoolsAdded++;
            }
        }
        await db.SaveChangesAsync();

        foreach (var group in file.Seats.GroupBy(s => s.SchoolCode))
        {
            if (withAllotments.Contains(group.Key)) { result.SchoolsSkipped.Add(group.Key); continue; }
            await db.Seats.Where(s => s.Year == year && s.SchoolCode == group.Key).ExecuteDeleteAsync();
            db.Seats.AddRange(group);
            result.SeatsSaved += group.Count();
        }
        db.Audit.Add(new AuditEntry
        {
            At = DateTime.UtcNow, User = user, Action = "SeatMatrixImported", Entity = "Seat", EntityId = year,
            Details = $"{file.Schools.Count} schools, {result.SeatsSaved} seats saved, {result.SchoolsSkipped.Count} schools kept (already have allotments)",
        });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return result;
    }

    public sealed class SaveResult
    {
        public int SchoolsAdded { get; set; }
        public int SeatsSaved { get; set; }
        public List<int> SchoolsSkipped { get; } = [];
    }
}
