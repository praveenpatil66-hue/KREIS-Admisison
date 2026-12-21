using System.Security.Cryptography;
using System.Text;
using KreisAdmission.Core.Data;
using KreisAdmission.Core.Domain;
using KreisAdmission.Core.Services;
using Microsoft.EntityFrameworkCore;

namespace KreisAdmission.Core.Allotting;

/// <summary>A vacant regular seat the GO lets another kind of student take, and how many students are waiting for it.</summary>
public sealed record ConversionLine(int SeatId, int School, string SchoolName, string District, int SeatNo, SeatCode From, SeatCode To, int Waiting);

public sealed record ConversionPreview(string Year, string? District, string Fingerprint, int VacantRegular, IReadOnlyList<ConversionLine> Lines)
{
    /// <summary>Vacant regular seats left as they are: students of their own kind are still waiting, or nobody is waiting for any kind the GO allows.</summary>
    public int Unchanged => VacantRegular - Lines.Count;
}

/// <summary>
/// The order in which an empty seat of one category passes to other categories (GO 12-11-2021, para 10).
/// Kept as editable text, one line per category, e.g. "SC: ST, C1, 2A, 2B, 3A, 3B", so head office can correct it without a code change.
/// </summary>
public static class ConversionOrder
{
    public const string SettingKey = "GoConversionOrder";

    public static readonly string[] CategoryCodes = ["SC", "ST", "C1", "2A", "2B", "3A", "3B"];

    /// <summary>
    /// As read from GO 12-11-2021 para 10. The 2B line in the GO has a typing mistake; it is read here as
    /// Cat-1, 2A, 3A, 3B, SC, ST until KREIS confirms it.
    /// </summary>
    public const string Default =
        "SC: ST, C1, 2A, 2B, 3A, 3B\n" +
        "ST: SC, C1, 2A, 2B, 3A, 3B\n" +
        "C1: 2A, 2B, 3A, 3B, SC, ST\n" +
        "2A: C1, 2B, 3A, 3B, SC, ST\n" +
        "2B: C1, 2A, 3A, 3B, SC, ST\n" +
        "3A: C1, 2A, 2B, 3B, SC, ST\n" +
        "3B: C1, 2A, 2B, 3A, SC, ST";

    public static Dictionary<string, List<string>> Parse(string text, List<string> errors)
    {
        var order = new Dictionary<string, List<string>>();
        var lineNo = 0;
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            lineNo++;
            var line = raw.Trim();
            if (line.Length == 0) continue;
            var parts = line.Split(':', 2);
            var from = Code(parts[0]);
            if (parts.Length < 2 || from is null) { errors.Add($"line {lineNo}: write it like \"SC: ST, C1, 2A\""); continue; }
            if (order.ContainsKey(from)) { errors.Add($"line {lineNo}: {from} is given twice"); continue; }
            var to = new List<string>();
            foreach (var t in parts[1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var c = Code(t);
                if (c is null) errors.Add($"line {lineNo}: '{t}' is not one of {string.Join(", ", CategoryCodes)}");
                else if (c == from) errors.Add($"line {lineNo}: {from} cannot pass to itself");
                else if (to.Contains(c)) errors.Add($"line {lineNo}: {c} is given twice");
                else to.Add(c);
            }
            order[from] = to;
        }
        foreach (var c in CategoryCodes.Where(c => !order.ContainsKey(c))) errors.Add($"the order for {c} is missing");
        return order;
    }

    private static string? Code(string text)
    {
        var t = text.Trim().ToUpperInvariant().Replace(" ", "").Replace("-", "");
        t = t switch { "CAT1" or "CATEGORY1" or "I" => "C1", _ => t };
        return CategoryCodes.Contains(t) ? t : null;
    }
}

/// <summary>
/// GO 12-11-2021 para 10: a regular seat nobody of its own kind is waiting for passes first to the other gender of the
/// same category (co-education schools only), then to the next category in the GO's order. Only regular seats change;
/// special seats keep their group until head office decides otherwise. The officer previews, then confirms.
/// </summary>
public sealed class GoConversion(AdmissionDb db, TimeProvider clock, AllotmentRunner runner)
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<string> OrderTextAsync() =>
        (await db.Settings.FindAsync(ConversionOrder.SettingKey))?.Value is { Length: > 0 } v ? v : ConversionOrder.Default;

    public async Task SaveOrderAsync(string text, AreaScope who)
    {
        if (!who.IsHeadOffice) throw new AdmissionRuleException("Only head office can change the conversion order.");
        var errors = new List<string>();
        var order = ConversionOrder.Parse(text, errors);
        if (errors.Count > 0) throw new AdmissionRuleException("The order has mistakes: {0}", string.Join("; ", errors));
        var clean = string.Join("\n", ConversionOrder.CategoryCodes.Select(c => $"{c}: {string.Join(", ", order[c])}"));
        var s = await db.Settings.FindAsync(ConversionOrder.SettingKey);
        var before = s?.Value ?? ConversionOrder.Default;
        if (s is null) db.Settings.Add(new Setting { Key = ConversionOrder.SettingKey, Value = clean });
        else s.Value = clean;
        db.Audit.Add(new AuditEntry { At = Now, User = who.UserName, Action = "ConversionOrderChanged", Entity = "Setting", EntityId = ConversionOrder.SettingKey,
            Details = $"{before.Replace("\n", " | ")} → {clean.Replace("\n", " | ")}" });
        await db.SaveChangesAsync();
    }

    private async Task CheckAllowedAsync(string year, string? district, AreaScope who)
    {
        if (who.IsHeadOffice) { }
        else if (who.Role == Roles.District && district is not null && string.Equals(who.District, district, StringComparison.OrdinalIgnoreCase))
        {
            if (!await runner.HandedOverAsync(year)) throw new AdmissionRuleException("District rounds start after head office hands over to districts.");
        }
        else throw new AdmissionRuleException("You can convert seats only in your own district.");
        if (!await db.Rounds.AnyAsync(r => r.Year == year && r.Kind != RoundKind.Exception))
            throw new AdmissionRuleException("Run an allotment round first: seats are converted only when they stay empty after a round.");
    }

    public async Task<ConversionPreview> PreviewAsync(string year, string? district, AreaScope who)
    {
        await CheckAllowedAsync(year, district, who);
        return await BuildAsync(year, district);
    }

    private async Task<ConversionPreview> BuildAsync(string year, string? district)
    {
        var errors = new List<string>();
        var order = ConversionOrder.Parse(await OrderTextAsync(), errors);
        if (errors.Count > 0) order = ConversionOrder.Parse(ConversionOrder.Default, errors = []);

        var schools = (await db.Schools.AsNoTracking().Select(s => new { s.Code, s.Name, s.District, s.Taluk, s.Type }).ToListAsync())
            .ToDictionary(s => s.Code);
        bool InScope(string d) => district is null || string.Equals(d, district, StringComparison.OrdinalIgnoreCase);

        var seats = await db.Seats.AsNoTracking().Where(s => s.Year == year)
            .Select(s => new { s.Id, s.SchoolCode, s.MatrixNo, s.Category, s.ScInternal, s.Gender, s.Group, s.OriginalGroup, s.Locality, s.IsExtra, s.ConvertedAt })
            .ToListAsync();
        var held = (await db.Allotments.Where(a => a.Year == year && (a.Status == AllotmentStatus.Allotted || a.Status == AllotmentStatus.Admitted))
            .Select(a => new { a.SeatId, a.KeaStudentId }).ToListAsync());
        var heldSeats = held.Select(a => a.SeatId).ToHashSet();
        var withSeat = held.Where(a => a.KeaStudentId != null).Select(a => a.KeaStudentId!.Value).ToHashSet();
        var dropped = (await db.Allotments.Where(a => a.Year == year && a.KeaStudentId != null &&
                (a.Status == AllotmentStatus.NotReported || a.Status == AllotmentStatus.Declined || a.Status == AllotmentStatus.Left))
            .Select(a => a.KeaStudentId!.Value).ToListAsync()).ToHashSet();
        var specialMayTakeRegular = seats.Any(s => s.ConvertedAt != null && s.OriginalGroup != SeatCode.Regular && s.Group == SeatCode.Regular);
        var registerClaims = (await db.SpecialApplications.Where(a => a.Year == year && a.DocumentsVerified && a.KeaApplicationNo != null)
            .Select(a => a.KeaApplicationNo!).ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Students still waiting for a regular seat, counted per school, category, gender and whether they live in the school's taluk.
        var waitingLocal = new Dictionary<(int, string, string?, char), int>();
        var waitingOther = new Dictionary<(int, string, string?, char), int>();
        var kea = await db.KeaStudents.AsNoTracking().Where(k => k.Year == year)
            .Select(k => new { k.Id, k.ApplicationNo, k.Category, k.ScInternal, k.Gender, k.District, k.Taluk, k.Options, k.SpecialClaim }).ToListAsync();
        foreach (var k in kea)
        {
            if (!InScope(k.District) || withSeat.Contains(k.Id) || dropped.Contains(k.Id)) continue;
            var claimsSpecial = !string.IsNullOrEmpty(k.SpecialClaim) || registerClaims.Contains(k.ApplicationNo);
            if (claimsSpecial && !specialMayTakeRegular) continue;
            foreach (var code in k.Options.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(int.Parse))
            {
                if (!schools.TryGetValue(code, out var sc)) continue;
                var local = Same(sc.District, k.District) && Same(sc.Taluk, k.Taluk);
                var key = (code, k.Category, k.ScInternal, k.Gender);
                var d = local ? waitingLocal : waitingOther;
                d[key] = d.GetValueOrDefault(key) + 1;
            }
        }
        int Waiting((int, string, string?, char) key, char locality) =>
            waitingLocal.GetValueOrDefault(key) + (locality == 'N' ? waitingOther.GetValueOrDefault(key) : 0);
        void Take((int, string, string?, char) key, char locality)
        {
            if (locality == 'N' && waitingOther.GetValueOrDefault(key) > 0) waitingOther[key]--;
            else if (waitingLocal.GetValueOrDefault(key) > 0) waitingLocal[key]--;
        }

        var vacant = seats.Where(s => !s.IsExtra && s.Group == SeatCode.Regular && !heldSeats.Contains(s.Id) &&
                                      schools.TryGetValue(s.SchoolCode, out var sc) && InScope(sc.District))
            .OrderBy(s => s.SchoolCode).ThenBy(s => s.MatrixNo).ToList();
        var numbers = SeatNumbers.Number(seats.Where(s => vacant.Any(v => v.SchoolCode == s.SchoolCode)).Select(s => (s.Id, s.SchoolCode, s.MatrixNo)));
        var lines = new List<ConversionLine>();
        foreach (var s in vacant)
        {
            var own = (s.SchoolCode, s.Category, s.ScInternal, s.Gender);
            // Students of the seat's own kind are waiting: the next round fills it as it is.
            if (Waiting(own, s.Locality) > 0) { Take(own, s.Locality); continue; }
            var school = schools[s.SchoolCode];
            foreach (var (cat, sc, g) in Chain(s.Category, s.ScInternal, s.Gender, school.Type, order))
            {
                var key = (s.SchoolCode, cat, sc, g);
                var n = Waiting(key, s.Locality);
                if (n == 0) continue;
                Take(key, s.Locality);
                lines.Add(new ConversionLine(s.Id, s.SchoolCode, school.Name, school.District, numbers.GetValueOrDefault(s.Id),
                    new SeatCode(s.Category, s.ScInternal, s.Gender, s.Group, s.Locality), new SeatCode(cat, sc, g, s.Group, s.Locality), n));
                break;
            }
        }
        var sb = new StringBuilder($"{year}|{district}|");
        foreach (var l in lines) sb.Append(l.SeatId).Append(l.To).Append(';');
        sb.Append(string.Join(",", heldSeats.OrderBy(x => x)));
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())))[..32];
        return new ConversionPreview(year, district, fingerprint, vacant.Count, lines);
    }

    /// <summary>
    /// The kinds of student an empty seat may pass to, in the GO's order: the other gender of the same category first
    /// (co-education schools only; a girls' school takes girls only), then each next category, same gender before the other.
    /// Within SC, the other SC internal groups come before the next category (not written in the GO; to be confirmed by KREIS).
    /// </summary>
    public static IEnumerable<(string Category, string? ScInternal, char Gender)> Chain(string category, string? scInternal, char gender,
        string schoolType, IReadOnlyDictionary<string, List<string>> order)
    {
        var t = schoolType.ToUpperInvariant();
        var genders = t.Contains("GIRL") ? ['F'] : t.Contains("BOY") ? ['M'] : new[] { gender, gender == 'M' ? 'F' : 'M' };
        if (!genders.Contains(gender)) genders = [gender];
        foreach (var g in genders.Where(g => g != gender)) yield return (category, scInternal, g);
        if (category == "SC")
            foreach (var x in new[] { "A", "B", "C" }.Where(x => x != scInternal))
                foreach (var g in genders) yield return ("SC", x, g);
        foreach (var next in order.GetValueOrDefault(category) ?? [])
        {
            if (next == "SC")
                foreach (var x in new[] { "A", "B", "C" })
                    foreach (var g in genders) yield return ("SC", x, g);
            else
                foreach (var g in genders) yield return (next, null, g);
        }
    }

    /// <summary>Converts the previewed seats, if nothing changed since the preview.</summary>
    public async Task<int> ConfirmAsync(string year, string? district, string fingerprint, AreaScope who)
    {
        await CheckAllowedAsync(year, district, who);
        await using var tx = await db.Database.BeginTransactionAsync();
        var p = await BuildAsync(year, district);
        if (p.Fingerprint != fingerprint)
            throw new AdmissionRuleException("Seats or students changed after this preview was made. Make a fresh preview and check it again.");
        if (p.Lines.Count == 0) throw new AdmissionRuleException("No seat needs converting now.");
        var now = Now;
        var lastRound = await db.Rounds.Where(r => r.Year == year).MaxAsync(r => (int?)r.Number);
        var ids = p.Lines.Select(l => l.SeatId).ToList();
        var seats = await db.Seats.Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id);
        foreach (var l in p.Lines)
        {
            var s = seats[l.SeatId];
            if (s.OriginalCategory.Length == 0) { s.OriginalCategory = s.Category; s.OriginalScInternal = s.ScInternal; s.OriginalGender = s.Gender; }
            s.Category = l.To.Category; s.ScInternal = l.To.ScInternal; s.Gender = l.To.Gender;
            s.ConvertedAt = now; s.ConvertedBy = who.UserName; s.ConvertedAfterRound = lastRound;
            db.Audit.Add(new AuditEntry { At = now, User = who.UserName, Action = "SeatConvertedByGo", Entity = "Seat", EntityId = s.Id.ToString(),
                SchoolCode = s.SchoolCode, Details = $"{l.From} → {l.To} (GO 12-11-2021 para 10), {l.Waiting} waiting" });
        }
        db.Audit.Add(new AuditEntry { At = now, User = who.UserName, Action = "GoConversionConfirmed", Entity = "Seat", EntityId = year,
            Details = $"{p.Lines.Count} vacant regular seats converted{(district is null ? "" : $" in {district}")}" });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return p.Lines.Count;
    }

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
