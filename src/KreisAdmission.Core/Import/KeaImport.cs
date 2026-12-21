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
    /// <summary>The file had marks but no ranks, so the ranks were worked out from the marks.</summary>
    public bool RankedByMarks { get; set; }
    /// <summary>Children whose marks equal another child's in the same district (placed by the tie-break).</summary>
    public int Tied { get; set; }
}

public sealed record KeaSaveResult(int Added, int Updated, int Unchanged, int NotInFile);

/// <summary>
/// Reads KEA's student list: marks (or merit rank), category, residence and school options.
/// KEA sends marks without ranks: the website then ranks each district's children by marks (see <see cref="TieBreak"/>).
/// PROVISIONAL column names, to be matched to KEA's real file when KREIS shares a sample:
/// APPLICATION NO, RANK, STUDENT NAME, GENDER, CATEGORY, DISTRICT, TALUK, and the options either as
/// OPTION 1, OPTION 2, ... columns or one OPTIONS column (school codes separated by commas).
/// Optional: MARKS, DATE OF BIRTH, SPECIAL CATEGORY (A1..E1, several allowed, e.g. "C2, D1"), PARENT MOBILE.
/// KEA gives ranks district-wise: a rank is unique within a district, and a student's options must be schools in their own district.
/// </summary>
public static class KeaImport
{
    public static readonly string[] Required = ["APPLICATION NO", "STUDENT NAME", "GENDER", "CATEGORY", "DISTRICT", "TALUK"];

    /// <summary>
    /// How children with equal marks in a district are ordered when KEA sends marks without ranks.
    /// PROVISIONAL (KREIS to decide): the older child first, then the lower application number.
    /// </summary>
    public const string TieBreak = "older child first, then lower application number (provisional)";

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

    /// <summary>Reads special claims such as "C2, D1" into "C2,D1"; adds an error for any code that is not A1–E1.</summary>
    internal static string? ParseClaims(string text, List<string> errors)
    {
        var codes = text.Split(new[] { ',', ';', ' ', '/' }, StringSplitOptions.RemoveEmptyEntries).Select(c => c.Trim().ToUpperInvariant()).ToList();
        if (codes.Count == 0) return null;
        foreach (var c in codes.Where(c => SpecialGroups.FindSub(c) is null))
            errors.Add($"special category '{c}' is not one of A1–E1");
        foreach (var d in codes.GroupBy(c => c).Where(g => g.Count() > 1))
            errors.Add($"special category {d.Key} is given {d.Count()} times");
        var joined = string.Join(",", codes.Distinct());
        if (joined.Length > 40) errors.Add("too many special categories");
        return joined;
    }

    /// <summary>Reads the school options from OPTION n columns or one OPTIONS column.</summary>
    internal static List<int> ParseOptions(SheetRow r, List<int> optionCols, int cOptions, List<string> errors)
    {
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
        return options;
    }

    internal static List<int> OptionColumns(Sheet sheet)
    {
        var optionCols = new List<int>();
        for (var i = 1; i <= 100; i++)
        {
            var c = sheet.Col($"OPTION {i}");
            if (c < 0) break;
            optionCols.Add(c);
        }
        return optionCols;
    }

    internal static DateOnly? ParseDate(string s)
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
        if (cRank < 0 && cMarks < 0)
        {
            file.Errors.Add(new(0, "The file needs a MARKS column (or a RANK column)."));
            return file;
        }
        // KEA sends marks; ranks are worked out from them unless the file gives ranks for every child.
        var withRank = cRank >= 0 ? sheet.Rows.Count(r => r[cRank].Length > 0) : 0;
        if (withRank > 0 && withRank < sheet.Rows.Count)
        {
            file.Errors.Add(new(0, $"{withRank} of {sheet.Rows.Count} rows have a rank. Give a rank for every child, or leave the RANK column empty and the ranks will be worked out from the marks."));
            return file;
        }
        var byMarks = withRank == 0;
        file.RankedByMarks = byMarks;
        var optionCols = OptionColumns(sheet);
        if (optionCols.Count == 0 && cOptions < 0)
        {
            file.Errors.Add(new(0, "The file needs the school options: columns OPTION 1, OPTION 2, ... or one OPTIONS column."));
            return file;
        }

        // Repeats are checked on every row, including rows with other problems.
        var seen = new List<(int Row, string No, int? Rank, string District)>();
        foreach (var r in sheet.Rows)
        {
            var errors = new List<string>();
            var no = r[cNo];
            seen.Add((r.RowNumber, no.EndsWith(".0") ? no[..^2] : no, r.Int(cRank), Divisions.NormaliseDistrict(r[cDist])));
            if (no.EndsWith(".0")) no = no[..^2];
            if (no.Length == 0) errors.Add("application number is missing");
            else if (no.Length > 30) errors.Add("application number is longer than 30 characters");
            var rank = byMarks ? 0 : r.Int(cRank);
            if (!byMarks && rank is null or < 1) errors.Add($"rank '{r[cRank]}' should be a whole number from 1");
            decimal? marks = null;
            if (cMarks >= 0 && r[cMarks].Length > 0)
            {
                if (decimal.TryParse(r[cMarks], NumberStyles.Float, CultureInfo.InvariantCulture, out var m) && m >= 0) marks = m;
                else errors.Add($"marks '{r[cMarks]}' is not a number");
            }
            else if (byMarks) errors.Add("marks are missing");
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
            var special = cSpecial >= 0 ? ParseClaims(r[cSpecial], errors) : null;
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
            var options = ParseOptions(r, optionCols, cOptions, errors);

            if (errors.Count > 0) { file.Errors.Add(new(r.RowNumber, string.Join("; ", errors))); continue; }
            file.Rows.Add(new KeaRow(r.RowNumber, no, rank!.Value, marks, name, g, dob, cat, sc, special, district, taluk, mobile, options));
        }
        foreach (var dup in seen.Where(x => x.No.Length > 0).GroupBy(x => x.No, StringComparer.OrdinalIgnoreCase).Where(x => x.Count() > 1))
            file.Errors.Add(new(dup.First().Row, $"application number {dup.Key} appears {dup.Count()} times (rows {string.Join(", ", dup.Select(x => x.Row))})"));
        foreach (var dup in seen.Where(x => x.Rank is not null).GroupBy(x => (x.District, x.Rank!.Value)).Where(x => x.Count() > 1))
            file.Errors.Add(new(dup.First().Row, $"rank {dup.Key.Value} appears {dup.Count()} times in {dup.Key.District} district (rows {string.Join(", ", dup.Select(x => x.Row))})"));
        if (byMarks && file.Ok) RankByMarks(file);
        return file;
    }

    /// <summary>
    /// Ranks each district's children by marks, highest first. Equal marks: see <see cref="TieBreak"/>
    /// (a child with no date of birth comes after those with one).
    /// </summary>
    private static void RankByMarks(KeaFile file)
    {
        var ranked = new List<KeaRow>();
        foreach (var district in file.Rows.GroupBy(r => r.District))
        {
            var ordered = district
                .OrderByDescending(r => r.Marks)
                .ThenBy(r => r.DateOfBirth ?? DateOnly.MaxValue)
                .ThenBy(r => r.ApplicationNo.Length).ThenBy(r => r.ApplicationNo, StringComparer.OrdinalIgnoreCase)
                .ToList();
            ranked.AddRange(ordered.Select((r, i) => r with { Rank = i + 1 }));
            file.Tied += district.GroupBy(r => r.Marks).Where(g => g.Count() > 1).Sum(g => g.Count());
        }
        file.Rows.Clear();
        file.Rows.AddRange(ranked.OrderBy(r => r.Row));
    }

    public static string Normalise(string s) => string.Join(' ', s.Trim().ToUpperInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Schools with seats in <paramref name="year"/>, and their district.</summary>
    internal static async Task<Dictionary<int, string>> SchoolDistrictsAsync(AdmissionDb db, string year) =>
        (await db.Seats.Where(s => s.Year == year).Select(s => new { s.SchoolCode, s.School!.District }).Distinct().ToListAsync())
            .GroupBy(s => s.SchoolCode).ToDictionary(g => g.Key, g => g.First().District);

    /// <summary>Options must be schools with seats this year, in the student's own district (the district is the unit of allotment).</summary>
    internal static void CheckOptions(Dictionary<int, string> schools, string year, int row, string district, IReadOnlyList<int> options, List<ImportError> errors)
    {
        var missing = options.Where(o => !schools.ContainsKey(o)).ToList();
        if (missing.Count > 0)
            errors.Add(new(row, $"school option(s) {string.Join(", ", missing)} have no seats in the {year} seat matrix"));
        var outside = options.Where(o => schools.TryGetValue(o, out var d) && !string.Equals(d, district, StringComparison.OrdinalIgnoreCase)).ToList();
        if (outside.Count > 0)
            errors.Add(new(row, $"school option(s) {string.Join(", ", outside)} are outside the student's district {district}; options must be in the student's own district"));
    }

    /// <summary>Checks the rows against the database: every option is a school with seats this year in the student's district, ranks do not clash with students already loaded.</summary>
    public static async Task CheckAgainstDbAsync(AdmissionDb db, KeaFile file, string year)
    {
        var schools = await SchoolDistrictsAsync(db, year);
        if (schools.Count == 0) { file.Errors.Add(new(0, $"Upload the {year} seat matrix before the KEA list.")); return; }
        foreach (var r in file.Rows) CheckOptions(schools, year, r.Row, r.District, r.Options, file.Errors);
        var existing = await db.KeaStudents.Where(k => k.Year == year).Select(k => new { k.ApplicationNo, k.Rank, k.District, k.Gender, k.Category, k.ScInternal }).ToListAsync();
        var inFile = file.Rows.Select(r => r.ApplicationNo).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var otherRanks = existing.Where(e => !inFile.Contains(e.ApplicationNo)).ToDictionary(e => (e.District, e.Rank), e => e.ApplicationNo);
        foreach (var r in file.Rows)
            if (otherRanks.TryGetValue((r.District, r.Rank), out var other))
                file.Errors.Add(new(r.Row, $"rank {r.Rank} in {r.District} district is already held by application {other}, which is not in this file"));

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
            Details = $"{added} added, {updated} updated, {same} unchanged, file {sourceFile}" +
                (file.RankedByMarks ? $"; ranked by marks within each district, equal marks: {TieBreak}; {file.Tied} children with equal marks" : ""),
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
