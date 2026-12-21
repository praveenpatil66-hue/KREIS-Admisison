using System.Globalization;
using KreisAdmission.Core.Data;
using KreisAdmission.Core.Domain;
using KreisAdmission.Core.Services;
using Microsoft.EntityFrameworkCore;

namespace KreisAdmission.Core.Import;

public sealed record SpecialRow(int Row, string ApplicationNo, DateTime ReceivedAt, string Name, char Gender, DateOnly? DateOfBirth,
    string Category, string? ScInternal, string Claims, string District, string Taluk, string? ParentMobile, IReadOnlyList<int> Options,
    string? KeaApplicationNo, bool DocumentsVerified);

public sealed class SpecialFile
{
    public List<SpecialRow> Rows { get; } = [];
    public List<ImportError> Errors { get; } = [];
    public bool Ok => Errors.Count == 0;
}

/// <summary>
/// Reads the register of applications for special seats (groups A–E), which are given without the entrance exam
/// (GO 27-04-2026): children who also wrote the exam come first, then the rest in the order received.
/// Columns: APPLICATION NO, RECEIVED ON (date and time), STUDENT NAME, GENDER, CATEGORY, SPECIAL CATEGORY (A1–E1, several allowed),
/// DISTRICT, TALUK, DOCUMENTS VERIFIED (Y/N), and OPTION 1, OPTION 2, ... or OPTIONS.
/// Optional: KEA APPLICATION NO (if the child wrote the exam), DATE OF BIRTH, PARENT MOBILE.
/// </summary>
public static class SpecialImport
{
    public static readonly string[] Required =
        ["APPLICATION NO", "RECEIVED ON", "STUDENT NAME", "GENDER", "CATEGORY", "SPECIAL CATEGORY", "DISTRICT", "TALUK", "DOCUMENTS VERIFIED"];

    private static readonly string[] TimeFormats =
    [
        "dd-MM-yyyy HH:mm:ss", "dd-MM-yyyy HH:mm", "dd/MM/yyyy HH:mm:ss", "dd/MM/yyyy HH:mm", "d-M-yyyy H:mm", "d/M/yyyy H:mm",
        "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-ddTHH:mm",
    ];

    public static SpecialFile Read(Stream stream, string fileName)
    {
        var sheet = fileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)
            ? Sheet.FromCsv(stream, Required)
            : Sheet.FromExcel(stream, Required);
        if (sheet is null)
        {
            var f = new SpecialFile();
            f.Errors.Add(new(0, "The file needs these columns: " + string.Join(", ", Required) + ", and OPTION 1, OPTION 2, ... (or OPTIONS)."));
            return f;
        }
        return Parse(sheet);
    }

    /// <summary>Date and time an application was received; a date alone means the start of that day.</summary>
    public static DateTime? ParseReceived(string s)
    {
        if (s.Length == 0) return null;
        if (DateTime.TryParseExact(s, TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) return t;
        if (KeaImport.ParseDate(s) is { } d && !s.Contains(':')) return d.ToDateTime(TimeOnly.MinValue);
        // Excel stores date-times as numbers.
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && n is > 20000 and < 80000)
            return DateTime.FromOADate(n);
        return null;
    }

    public static SpecialFile Parse(Sheet sheet)
    {
        var file = new SpecialFile();
        int cNo = sheet.Col("APPLICATION NO"), cAt = sheet.Col("RECEIVED ON"), cName = sheet.Col("STUDENT NAME"), cGen = sheet.Col("GENDER"),
            cCat = sheet.Col("CATEGORY"), cSpecial = sheet.Col("SPECIAL CATEGORY"), cDist = sheet.Col("DISTRICT"), cTaluk = sheet.Col("TALUK"),
            cVerified = sheet.Col("DOCUMENTS VERIFIED"), cKea = sheet.Col("KEA APPLICATION NO"), cDob = sheet.Col("DATE OF BIRTH"),
            cMobile = sheet.Col("PARENT MOBILE"), cOptions = sheet.Col("OPTIONS");
        var optionCols = KeaImport.OptionColumns(sheet);
        if (optionCols.Count == 0 && cOptions < 0)
        {
            file.Errors.Add(new(0, "The file needs the school options: columns OPTION 1, OPTION 2, ... or one OPTIONS column."));
            return file;
        }
        var seen = new List<(int Row, string No, string? Kea)>();
        foreach (var r in sheet.Rows)
        {
            var errors = new List<string>();
            var no = r[cNo].EndsWith(".0") ? r[cNo][..^2] : r[cNo];
            string? kea = cKea >= 0 && r[cKea].Length > 0 ? (r[cKea].EndsWith(".0") ? r[cKea][..^2] : r[cKea]).Trim() : null;
            seen.Add((r.RowNumber, no, kea));
            if (no.Length == 0) errors.Add("application number is missing");
            else if (no.Length > 30) errors.Add("application number is longer than 30 characters");
            if (kea is { Length: > 30 }) errors.Add("KEA application number is longer than 30 characters");
            var at = ParseReceived(r[cAt]);
            if (at is null) errors.Add($"received on '{r[cAt]}' should be a date and time like 25-05-2027 10:30");
            var name = r[cName];
            if (name.Length == 0) errors.Add("student name is missing");
            var g = r[cGen].ToUpperInvariant() switch { "M" or "MALE" or "BOY" => 'M', "F" or "FEMALE" or "GIRL" => 'F', _ => '?' };
            if (g == '?') errors.Add($"gender '{r[cGen]}' should be M or F");
            DateOnly? dob = null;
            if (cDob >= 0 && r[cDob].Length > 0)
            {
                dob = KeaImport.ParseDate(r[cDob]);
                if (dob is null) errors.Add($"date of birth '{r[cDob]}' should be like 25-06-2016");
            }
            if (!KeaImport.TryCategory(r[cCat], out var cat, out var sc))
                errors.Add($"category '{r[cCat]}' should be one of {string.Join(", ", Categories.ReportOrder)}");
            var claims = KeaImport.ParseClaims(r[cSpecial], errors);
            if (claims is null) errors.Add("special category is missing (A1–E1)");
            var district = r[cDist].Length > 0 ? Divisions.NormaliseDistrict(r[cDist]) : "";
            if (district.Length == 0) errors.Add("district is missing");
            else if (!Divisions.DistrictToDivision.ContainsKey(district)) errors.Add($"district '{r[cDist]}' is not a Karnataka district");
            var taluk = KeaImport.Normalise(r[cTaluk]);
            if (taluk.Length == 0) errors.Add("taluk is missing");
            var verified = r[cVerified].Trim().ToUpperInvariant() switch { "Y" or "YES" or "TRUE" or "1" => (bool?)true, "N" or "NO" or "FALSE" or "0" or "" => false, _ => null };
            if (verified is null) errors.Add($"documents verified '{r[cVerified]}' should be Y or N");
            string? mobile = null;
            if (cMobile >= 0 && r[cMobile].Length > 0)
            {
                mobile = AdmissionService.NormaliseMobile(r[cMobile].EndsWith(".0") ? r[cMobile][..^2] : r[cMobile]);
                if (mobile is null || mobile.Length != 10 || mobile[0] < '6') errors.Add($"parent mobile '{r[cMobile]}' is not a 10-digit mobile number");
            }
            var options = KeaImport.ParseOptions(r, optionCols, cOptions, errors);
            if (errors.Count > 0) { file.Errors.Add(new(r.RowNumber, string.Join("; ", errors))); continue; }
            file.Rows.Add(new SpecialRow(r.RowNumber, no, at!.Value, name, g, dob, cat, sc, claims!, district, taluk, mobile, options, kea, verified!.Value));
        }
        foreach (var dup in seen.Where(x => x.No.Length > 0).GroupBy(x => x.No, StringComparer.OrdinalIgnoreCase).Where(x => x.Count() > 1))
            file.Errors.Add(new(dup.First().Row, $"application number {dup.Key} appears {dup.Count()} times (rows {string.Join(", ", dup.Select(x => x.Row))})"));
        foreach (var dup in seen.Where(x => x.Kea is not null).GroupBy(x => x.Kea!, StringComparer.OrdinalIgnoreCase).Where(x => x.Count() > 1))
            file.Errors.Add(new(dup.First().Row, $"KEA application number {dup.Key} appears {dup.Count()} times (rows {string.Join(", ", dup.Select(x => x.Row))})"));
        return file;
    }

    /// <summary>Options in the child's own district with seats this year; a KEA application number must be in the KEA list, for the same child.</summary>
    public static async Task CheckAgainstDbAsync(AdmissionDb db, SpecialFile file, string year)
    {
        var schools = await KeaImport.SchoolDistrictsAsync(db, year);
        if (schools.Count == 0) { file.Errors.Add(new(0, $"Upload the {year} seat matrix before the special applications.")); return; }
        foreach (var r in file.Rows) KeaImport.CheckOptions(schools, year, r.Row, r.District, r.Options, file.Errors);
        var keaNos = file.Rows.Where(r => r.KeaApplicationNo is not null).Select(r => r.KeaApplicationNo!).ToList();
        var kea = keaNos.Count == 0 ? [] : (await db.KeaStudents.Where(k => k.Year == year)
                .Select(k => new { k.ApplicationNo, k.District, k.Gender, k.Category, k.ScInternal }).ToListAsync())
            .ToDictionary(k => k.ApplicationNo, StringComparer.OrdinalIgnoreCase);
        foreach (var r in file.Rows.Where(r => r.KeaApplicationNo is not null))
        {
            if (!kea.TryGetValue(r.KeaApplicationNo!, out var k))
                file.Errors.Add(new(r.Row, $"KEA application number {r.KeaApplicationNo} is not in the KEA list; import KEA's list first or leave it empty"));
            else if (!string.Equals(k.District, r.District, StringComparison.OrdinalIgnoreCase) || k.Gender != r.Gender || k.Category != r.Category || k.ScInternal != r.ScInternal)
                file.Errors.Add(new(r.Row, $"KEA application {r.KeaApplicationNo} has a different district, gender or category; check that it is the same child"));
        }
        // A child who already has a seat keeps their gender and category: the seat was given for them.
        var allotted = (await db.Allotments.Where(a => a.Year == year && a.SpecialApplicationId != null)
            .Select(a => new { a.SpecialApplication!.ApplicationNo, a.SpecialApplication.Gender, a.SpecialApplication.Category, a.SpecialApplication.ScInternal })
            .Distinct().ToListAsync()).ToDictionary(a => a.ApplicationNo, StringComparer.OrdinalIgnoreCase);
        foreach (var r in file.Rows)
            if (allotted.TryGetValue(r.ApplicationNo, out var e) && (e.Gender != r.Gender || e.Category != r.Category || e.ScInternal != r.ScInternal))
                file.Errors.Add(new(r.Row, $"application {r.ApplicationNo} already has a seat; its gender or category cannot change"));
    }

    public static async Task<KeaSaveResult> SaveAsync(AdmissionDb db, SpecialFile file, string year, string user, string? sourceFile, DateTime nowUtc)
    {
        if (!file.Ok) throw new InvalidOperationException("The file has errors and cannot be saved.");
        await using var tx = await db.Database.BeginTransactionAsync();
        var existing = await db.SpecialApplications.Where(k => k.Year == year).ToDictionaryAsync(k => k.ApplicationNo, StringComparer.OrdinalIgnoreCase);
        int added = 0, updated = 0, same = 0;
        foreach (var r in file.Rows)
        {
            var options = string.Join(",", r.Options);
            if (existing.TryGetValue(r.ApplicationNo, out var a))
            {
                if (a.ReceivedAt == r.ReceivedAt && a.Name == r.Name && a.Gender == r.Gender && a.DateOfBirth == r.DateOfBirth && a.Category == r.Category &&
                    a.ScInternal == r.ScInternal && a.Claims == r.Claims && a.District == r.District && a.Taluk == r.Taluk && a.ParentMobile == r.ParentMobile &&
                    a.Options == options && a.KeaApplicationNo == r.KeaApplicationNo && a.DocumentsVerified == r.DocumentsVerified) { same++; continue; }
                Fill(a, r, options, nowUtc);
                updated++;
            }
            else
            {
                db.SpecialApplications.Add(Fill(new SpecialApplication { Year = year, ApplicationNo = r.ApplicationNo }, r, options, nowUtc));
                added++;
            }
        }
        db.Audit.Add(new AuditEntry
        {
            At = nowUtc, User = user, Action = "SpecialApplicationsImported", Entity = "SpecialApplication", EntityId = year,
            Details = $"{added} added, {updated} updated, {same} unchanged, file {sourceFile}",
        });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        var fileNos = file.Rows.Select(r => r.ApplicationNo).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new(added, updated, same, existing.Keys.Count(k => !fileNos.Contains(k)));
    }

    private static SpecialApplication Fill(SpecialApplication a, SpecialRow r, string options, DateTime nowUtc)
    {
        a.ReceivedAt = r.ReceivedAt; a.Name = r.Name; a.Gender = r.Gender; a.DateOfBirth = r.DateOfBirth; a.Category = r.Category;
        a.ScInternal = r.ScInternal; a.Claims = r.Claims; a.District = r.District; a.Taluk = r.Taluk; a.ParentMobile = r.ParentMobile;
        a.Options = options; a.KeaApplicationNo = r.KeaApplicationNo; a.DocumentsVerified = r.DocumentsVerified; a.ImportedAt = nowUtc;
        return a;
    }
}
