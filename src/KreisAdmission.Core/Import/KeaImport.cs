using System.Globalization;
using KreisAdmission.Core.Data;
using KreisAdmission.Core.Domain;
using KreisAdmission.Core.Services;
using Microsoft.EntityFrameworkCore;

namespace KreisAdmission.Core.Import;

public sealed record KeaRow(int Row, string ApplicationNo, int Rank, decimal? Marks, string Name, char Gender, DateOnly? DateOfBirth,
    string Category, string? ScInternal, string? SpecialClaim, string District, string Taluk, string? ParentMobile, IReadOnlyList<int> Options);

public sealed class KeaFile
{
    public List<KeaRow> Rows { get; } = [];
    public List<ImportError> Errors { get; } = [];
    public bool Ok => Errors.Count == 0;
}

public sealed record KeaSaveResult(int Added, int Updated, int Unchanged, int NotInFile);

/// <summary>
/// Reads KEA's student list: merit rank, category, residence and school options.
/// PROVISIONAL column names, to be matched to KEA's real file when KREIS shares a sample:
/// APPLICATION NO, RANK, STUDENT NAME, GENDER, CATEGORY, DISTRICT, TALUK, and the options either as
/// OPTION 1, OPTION 2, ... columns or one OPTIONS column (school codes separated by commas).
/// Optional: MARKS, DATE OF BIRTH, SPECIAL CATEGORY (A1..E1), PARENT MOBILE.
/// </summary>
public static class KeaImport
{
    public static readonly string[] Required = ["APPLICATION NO", "RANK", "STUDENT NAME", "GENDER", "CATEGORY", "DISTRICT", "TALUK"];

    public static KeaFile Read(Stream stream, string fileName)
    {
        var sheet = fileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)
            ? Sheet.FromCsv(stream, Required)
            : Sheet.FromExcel(stream, Required);
        if (sheet is null)
        {
            var f = new KeaFile();
            f.Errors.Add(new(0, "The file needs these columns: " + string.Join(", ", Required) + ", and OPTION 1, OPTION 2, ... (or OPTIONS)."));
            return f;
        }
        return Parse(sheet);
    }

    /// <summary>Turns KEA's category text into the seat matrix's category and SC internal reservation.</summary>
    public static bool TryCategory(string text, out string category, out string? sc)
    {
        var t = text.Trim().ToUpperInvariant().Replace(" ", "").Replace("-", "").Replace("_", "");
        (category, sc) = t switch
        {
            "2A" or "IIA" => ("2A", null),
            "2B" or "IIB" => ("2B", null),
            "3A" or "IIIA" => ("3A", null),
            "3B" or "IIIB" => ("3B", null),
            "C1" or "CAT1" or "CATEGORY1" or "I" => ("C1", null),
            "GM" => ("GM", null),
            "ST" => ("ST", null),
            "SCA" => ("SC", "A"),
            "SCB" => ("SC", "B"),
            "SCC" => ("SC", "C"),
            _ => ("", (string?)null),
        };
        return category.Length > 0;
    }

    private static readonly string[] DateFormats = ["dd-MM-yyyy", "dd/MM/yyyy", "d-M-yyyy", "d/M/yyyy", "yyyy-MM-dd", "dd.MM.yyyy"];

    private static DateOnly? ParseDate(string s)
    {
        if (s.Length == 0) return null;
        if (DateOnly.TryParseExact(s, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d;
        // Excel stores dates as numbers.
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && n is > 20000 and < 80000)
            return DateOnly.FromDateTime(DateTime.FromOADate(n));
        return null;
    }

    public static KeaFile Parse(Sheet sheet)
    {
        var file = new KeaFile();
        int cNo = sheet.Col("APPLICATION NO"), cRank = sheet.Col("RANK"), cMarks = sheet.Col("MARKS"), cName = sheet.Col("STUDENT NAME"),
            cGen = sheet.Col("GENDER"), cDob = sheet.Col("DATE OF BIRTH"), cCat = sheet.Col("CATEGORY"), cSpecial = sheet.Col("SPECIAL CATEGORY"),
            cDist = sheet.Col("DISTRICT"), cTaluk = sheet.Col("TALUK"), cMobile = sheet.Col("PARENT MOBILE"), cOptions = sheet.Col("OPTIONS");
        var optionCols = new List<int>();
        for (var i = 1; i <= 100; i++)
        {
            var c = sheet.Col($"OPTION {i}");
            if (c < 0) break;
            optionCols.Add(c);
        }
        if (optionCols.Count == 0 && cOptions < 0)
        {
            file.Errors.Add(new(0, "The file needs the school options: columns OPTION 1, OPTION 2, ... or one OPTIONS column."));
            return file;
        }

        // Repeats are checked on every row, including rows with other problems.
        var seen = new List<(int Row, string No, int? Rank)>();
        foreach (var r in sheet.Rows)
        {
            var errors = new List<string>();
            var no = r[cNo];
            seen.Add((r.RowNumber, no.EndsWith(".0") ? no[..^2] : no, r.Int(cRank)));
            if (no.EndsWith(".0")) no = no[..^2];
            if (no.Length == 0) errors.Add("application number is missing");
            else if (no.Length > 30) errors.Add("application number is longer than 30 characters");
            var rank = r.Int(cRank);
            if (rank is null or < 1) errors.Add($"rank '{r[cRank]}' should be a whole number from 1");
            decimal? marks = null;
            if (cMarks >= 0 && r[cMarks].Length > 0)
            {
                if (decimal.TryParse(r[cMarks], NumberStyles.Float, CultureInfo.InvariantCulture, out var m) && m >= 0) marks = m;
                else errors.Add($"marks '{r[cMarks]}' is not a number");
            }
            var name = r[cName];
            if (name.Length == 0) errors.Add("student name is missing");
            var g = r[cGen].ToUpperInvariant() switch { "M" or "MALE" or "BOY" => 'M', "F" or "FEMALE" or "GIRL" => 'F', _ => '?' };
            if (g == '?') errors.Add($"gender '{r[cGen]}' should be M or F");
            DateOnly? dob = null;
            if (cDob >= 0 && r[cDob].Length > 0)
            {
                dob = ParseDate(r[cDob]);
                if (dob is null) errors.Add($"date of birth '{r[cDob]}' should be like 25-06-2016");
            }
            if (!TryCategory(r[cCat], out var cat, out var sc))
                errors.Add($"category '{r[cCat]}' should be one of {string.Join(", ", Categories.ReportOrder)}");
            string? special = cSpecial >= 0 && r[cSpecial].Length > 0 ? r[cSpecial].Trim().ToUpperInvariant() : null;
            if (special is not null && SpecialGroups.FindSub(special) is null)
                errors.Add($"special category '{special}' is not one of A1–E1");
            var district = r[cDist].Length > 0 ? Divisions.NormaliseDistrict(r[cDist]) : "";
            if (district.Length == 0) errors.Add("district is missing");
            else if (!Divisions.DistrictToDivision.ContainsKey(district)) errors.Add($"district '{r[cDist]}' is not a Karnataka district");
            var taluk = Normalise(r[cTaluk]);
            if (taluk.Length == 0) errors.Add("taluk is missing");
            string? mobile = null;
            if (cMobile >= 0 && r[cMobile].Length > 0)
            {
                mobile = AdmissionService.NormaliseMobile(r[cMobile].EndsWith(".0") ? r[cMobile][..^2] : r[cMobile]);
                if (mobile is null || mobile.Length != 10 || mobile[0] < '6') errors.Add($"parent mobile '{r[cMobile]}' is not a 10-digit mobile number");
            }
            var optionTexts = optionCols.Count > 0
                ? optionCols.Select(c => r[c]).Where(x => x.Length > 0).ToList()
                : r[cOptions].Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            var options = new List<int>();
            foreach (var o in optionTexts)
            {
                var t = o.EndsWith(".0") ? o[..^2] : o;
                if (int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out var code)) options.Add(code);
                else errors.Add($"school option '{o}' is not a school code");
            }
            if (optionTexts.Count == 0) errors.Add("the student has no school options");
            foreach (var d in options.GroupBy(x => x).Where(x => x.Count() > 1))
                errors.Add($"school {d.Key} is listed {d.Count()} times in the options");

            if (errors.Count > 0) { file.Errors.Add(new(r.RowNumber, string.Join("; ", errors))); continue; }
            file.Rows.Add(new KeaRow(r.RowNumber, no, rank!.Value, marks, name, g, dob, cat, sc, special, district, taluk, mobile, options));
        }
        foreach (var dup in seen.Where(x => x.No.Length > 0).GroupBy(x => x.No, StringComparer.OrdinalIgnoreCase).Where(x => x.Count() > 1))
            file.Errors.Add(new(dup.First().Row, $"application number {dup.Key} appears {dup.Count()} times (rows {string.Join(", ", dup.Select(x => x.Row))})"));
        foreach (var dup in seen.Where(x => x.Rank is not null).GroupBy(x => x.Rank!.Value).Where(x => x.Count() > 1))
            file.Errors.Add(new(dup.First().Row, $"rank {dup.Key} appears {dup.Count()} times (rows {string.Join(", ", dup.Select(x => x.Row))})"));
        return file;
    }

    public static string Normalise(string s) => string.Join(' ', s.Trim().ToUpperInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Checks the rows against the database: every option is a school with seats this year, ranks do not clash with students already loaded.</summary>
    public static async Task CheckAgainstDbAsync(AdmissionDb db, KeaFile file, string year)
    {
        var schools = (await db.Seats.Where(s => s.Year == year).Select(s => s.SchoolCode).Distinct().ToListAsync()).ToHashSet();
        if (schools.Count == 0) { file.Errors.Add(new(0, $"Upload the {year} seat matrix before the KEA list.")); return; }
        foreach (var r in file.Rows)
        {
            var missing = r.Options.Where(o => !schools.Contains(o)).ToList();
            if (missing.Count > 0)
                file.Errors.Add(new(r.Row, $"school option(s) {string.Join(", ", missing)} have no seats in the {year} seat matrix"));
        }
        var existing = await db.KeaStudents.Where(k => k.Year == year).Select(k => new { k.ApplicationNo, k.Rank, k.Gender, k.Category, k.ScInternal }).ToListAsync();
        var inFile = file.Rows.Select(r => r.ApplicationNo).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var otherRanks = existing.Where(e => !inFile.Contains(e.ApplicationNo)).ToDictionary(e => e.Rank, e => e.ApplicationNo);
        foreach (var r in file.Rows)
            if (otherRanks.TryGetValue(r.Rank, out var other))
                file.Errors.Add(new(r.Row, $"rank {r.Rank} is already held by application {other}, which is not in this file"));

        // A student who already has a seat keeps their gender and category: the seat was given for them.
        var allotted = (await db.Allotments.Where(a => a.Year == year && a.KeaStudentId != null)
            .Select(a => a.KeaStudent!.ApplicationNo).Distinct().ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var byNo = existing.ToDictionary(e => e.ApplicationNo, StringComparer.OrdinalIgnoreCase);
        foreach (var r in file.Rows)
            if (allotted.Contains(r.ApplicationNo) && byNo.TryGetValue(r.ApplicationNo, out var e) &&
                (e.Gender != r.Gender || e.Category != r.Category || e.ScInternal != r.ScInternal))
                file.Errors.Add(new(r.Row, $"application {r.ApplicationNo} already has a seat; its gender or category cannot change"));
    }

    /// <summary>Adds new students and updates the ones already loaded. Students not in the file are kept.</summary>
    public static async Task<KeaSaveResult> SaveAsync(AdmissionDb db, KeaFile file, string year, string user, string? sourceFile, DateTime nowUtc)
    {
        if (!file.Ok) throw new InvalidOperationException("The KEA file has errors and cannot be saved.");
        await using var tx = await db.Database.BeginTransactionAsync();
        var existing = await db.KeaStudents.Where(k => k.Year == year).ToDictionaryAsync(k => k.ApplicationNo, StringComparer.OrdinalIgnoreCase);
        int added = 0, updated = 0, same = 0;
        var changed = new List<(KeaStudent Student, KeaRow Row)>();
        foreach (var r in file.Rows)
        {
            var options = string.Join(",", r.Options);
            if (existing.TryGetValue(r.ApplicationNo, out var k))
            {
                if (k.Rank == r.Rank && k.Marks == r.Marks && k.Name == r.Name && k.Gender == r.Gender && k.DateOfBirth == r.DateOfBirth &&
                    k.Category == r.Category && k.ScInternal == r.ScInternal && k.SpecialClaim == r.SpecialClaim && k.District == r.District &&
                    k.Taluk == r.Taluk && k.ParentMobile == r.ParentMobile && k.Options == options) { same++; continue; }
                changed.Add((k, r));
                // Ranks are unique: park changed ranks out of the way first, so two students can swap ranks.
                k.Rank = -k.Id;
                updated++;
            }
            else
            {
                db.KeaStudents.Add(Fill(new KeaStudent { Year = year, ApplicationNo = r.ApplicationNo }, r, options, nowUtc));
                added++;
            }
        }
        if (changed.Count > 0) await db.SaveChangesAsync();
        foreach (var (k, r) in changed) Fill(k, r, string.Join(",", r.Options), nowUtc);
        db.Audit.Add(new AuditEntry
        {
            At = nowUtc, User = user, Action = "KeaListImported", Entity = "KeaStudent", EntityId = year,
            Details = $"{added} added, {updated} updated, {same} unchanged, file {sourceFile}",
        });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        var fileNos = file.Rows.Select(r => r.ApplicationNo).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var notInFile = existing.Keys.Count(k => !fileNos.Contains(k));
        return new(added, updated, same, notInFile);
    }

    private static KeaStudent Fill(KeaStudent k, KeaRow r, string options, DateTime nowUtc)
    {
        k.Rank = r.Rank; k.Marks = r.Marks; k.Name = r.Name; k.Gender = r.Gender; k.DateOfBirth = r.DateOfBirth;
        k.Category = r.Category; k.ScInternal = r.ScInternal; k.SpecialClaim = r.SpecialClaim; k.District = r.District;
        k.Taluk = r.Taluk; k.ParentMobile = r.ParentMobile; k.Options = options; k.ImportedAt = nowUtc;
        return k;
    }
}
