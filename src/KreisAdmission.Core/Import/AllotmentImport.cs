using KreisAdmission.Core.Data;
using KreisAdmission.Core.Domain;
using Microsoft.EntityFrameworkCore;

namespace KreisAdmission.Core.Import;

public sealed record AllotmentRow(int Row, string AllotmentNo, string StudentName, char Gender, int SchoolCode, SeatCode Code, string? SubGroup, string? SatsId);

public sealed class AllotmentFile
{
    public List<AllotmentRow> Rows { get; } = [];
    public List<ImportError> Errors { get; } = [];
    public bool Ok => Errors.Count == 0;
}

/// <summary>
/// Reads one round's allotment list exported from the online allotment system.
/// PROVISIONAL column names, to be matched to a real export when KREIS shares a sample:
/// ALLOTMENT NO, STUDENT NAME, GENDER, SCHOOL CODE, ALLOTTED CATEGORY, and optionally
/// SPECIAL SUB CATEGORY (A1..E1) and SATS ID.
/// </summary>
public static class AllotmentImport
{
    public static readonly string[] Required = ["ALLOTMENT NO", "STUDENT NAME", "GENDER", "SCHOOL CODE", "ALLOTTED CATEGORY"];

    public static AllotmentFile Read(Stream stream, string fileName)
    {
        var sheet = fileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)
            ? Sheet.FromCsv(stream, Required)
            : Sheet.FromExcel(stream, Required);
        if (sheet is null)
        {
            var f = new AllotmentFile();
            f.Errors.Add(new(0, "The file needs these columns: " + string.Join(", ", Required) + "."));
            return f;
        }
        return Parse(sheet);
    }

    public static AllotmentFile Parse(Sheet sheet)
    {
        var file = new AllotmentFile();
        int cNo = sheet.Col("ALLOTMENT NO"), cName = sheet.Col("STUDENT NAME"), cGen = sheet.Col("GENDER"),
            cSchool = sheet.Col("SCHOOL CODE"), cCode = sheet.Col("ALLOTTED CATEGORY"),
            cSub = sheet.Col("SPECIAL SUB CATEGORY"), cSats = sheet.Col("SATS ID");
        foreach (var r in sheet.Rows)
        {
            var errors = new List<string>();
            var no = r[cNo];
            if (no.EndsWith(".0")) no = no[..^2];
            if (no.Length == 0) errors.Add("allotment number is missing");
            var name = r[cName];
            if (name.Length == 0) errors.Add("student name is missing");
            var g = r[cGen].ToUpperInvariant() switch { "M" or "MALE" or "BOY" => 'M', "F" or "FEMALE" or "GIRL" => 'F', _ => '?' };
            if (g == '?') errors.Add($"gender '{r[cGen]}' should be M or F");
            var school = r.Int(cSchool);
            if (school is null) errors.Add($"school code '{r[cSchool]}' is not a number");
            if (!SeatCode.TryParse(r[cCode], out var code)) errors.Add($"seat code '{r[cCode]}' is not valid");
            else if (g != '?' && code.Gender != g) errors.Add($"a {(g == 'F' ? "girl" : "boy")} is allotted to a {(code.Gender == 'F' ? "girls'" : "boys'")} seat ({code})");
            string? sub = cSub >= 0 && r[cSub].Length > 0 ? r[cSub].ToUpperInvariant() : null;
            if (sub is not null)
            {
                var s = SpecialGroups.FindSub(sub);
                if (s is null) errors.Add($"special sub-category '{sub}' is not one of A1–E1");
                else if (code != default && s.Group != code.Group) errors.Add($"sub-category {sub} does not belong to seat group {code.Group}");
            }
            var sats = cSats >= 0 && r[cSats].Length > 0 ? r[cSats] : null;
            if (errors.Count > 0) { file.Errors.Add(new(r.RowNumber, string.Join("; ", errors))); continue; }
            file.Rows.Add(new AllotmentRow(r.RowNumber, no, name, g, school!.Value, code, sub, sats));
        }
        foreach (var dup in file.Rows.GroupBy(x => x.AllotmentNo).Where(x => x.Count() > 1))
            file.Errors.Add(new(dup.First().Row, $"allotment number {dup.Key} appears {dup.Count()} times (rows {string.Join(", ", dup.Select(x => x.Row))})"));
        return file;
    }

    /// <summary>Checks the rows against the database: school exists, enough vacant seats of each code, allotment numbers not used before.</summary>
    public static async Task CheckAgainstDbAsync(AdmissionDb db, AllotmentFile file, string year)
    {
        var schools = (await db.Schools.Select(s => s.Code).ToListAsync()).ToHashSet();
        var usedNos = (await db.Allotments.Where(a => a.Year == year).Select(a => a.AllotmentNo).ToListAsync()).ToHashSet();
        var vacant = await VacantSeatsAsync(db, year);

        foreach (var r in file.Rows)
        {
            if (!schools.Contains(r.SchoolCode)) file.Errors.Add(new(r.Row, $"school {r.SchoolCode} is not in the seat matrix"));
            if (usedNos.Contains(r.AllotmentNo)) file.Errors.Add(new(r.Row, $"allotment number {r.AllotmentNo} was already imported this year"));
        }
        foreach (var g in file.Rows.Where(r => schools.Contains(r.SchoolCode)).GroupBy(r => (r.SchoolCode, Code: r.Code.ToString())))
        {
            var free = vacant.TryGetValue(g.Key, out var list) ? list.Count : 0;
            if (g.Count() > free)
                file.Errors.Add(new(g.First().Row,
                    $"school {g.Key.SchoolCode} has {free} vacant {g.Key.Code} seat(s) but {g.Count()} students are allotted to it (rows {string.Join(", ", g.Select(x => x.Row))})"));
        }
    }

    private static async Task<Dictionary<(int, string), List<Seat>>> VacantSeatsAsync(AdmissionDb db, string year)
    {
        var seats = await db.Seats.Where(s => s.Year == year &&
                !s.Allotments.Any(a => a.Status == AllotmentStatus.Allotted || a.Status == AllotmentStatus.Admitted))
            .OrderBy(s => s.MatrixNo).ToListAsync();
        return seats.GroupBy(s => (s.SchoolCode, s.Code.ToString())).ToDictionary(g => g.Key, g => g.ToList());
    }

    /// <summary>Saves a checked file as a new round: each student is placed on the lowest-numbered vacant seat with their seat code.</summary>
    public static async Task<Round> SaveAsync(AdmissionDb db, AllotmentFile file, string year, string roundName,
        DateOnly opensOn, DateOnly closesOn, string user, string? sourceFile, DateTime nowUtc)
    {
        if (!file.Ok) throw new InvalidOperationException("The allotment file has errors and cannot be saved.");
        if (closesOn < opensOn) throw new InvalidOperationException("The closing date is before the opening date.");
        await using var tx = await db.Database.BeginTransactionAsync();
        var vacant = await VacantSeatsAsync(db, year);
        var number = (await db.Rounds.Where(r => r.Year == year).MaxAsync(r => (int?)r.Number) ?? 0) + 1;
        var round = new Round
        {
            Year = year, Number = number, Name = string.IsNullOrWhiteSpace(roundName) ? $"Round {number}" : roundName.Trim(),
            OpensOn = opensOn, ClosesOn = closesOn, ImportedAt = nowUtc, ImportedBy = user, SourceFile = sourceFile,
        };
        db.Rounds.Add(round);
        foreach (var r in file.Rows)
        {
            var list = vacant[(r.SchoolCode, r.Code.ToString())];
            var seat = list[0];
            list.RemoveAt(0);
            db.Allotments.Add(new Allotment
            {
                Round = round, SeatId = seat.Id, Year = year, AllotmentNo = r.AllotmentNo, StudentName = r.StudentName,
                Gender = r.Gender, SubGroup = r.SubGroup, SatsId = r.SatsId, Status = AllotmentStatus.Allotted,
                UpdatedAt = nowUtc, UpdatedBy = user,
            });
        }
        db.Audit.Add(new AuditEntry
        {
            At = nowUtc, User = user, Action = "AllotmentImported", Entity = "Round", EntityId = $"{year} #{number}",
            Details = $"{round.Name}: {file.Rows.Count} students, open {opensOn:yyyy-MM-dd} to {closesOn:yyyy-MM-dd}, file {sourceFile}",
        });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return round;
    }
}
