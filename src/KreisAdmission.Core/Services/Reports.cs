using KreisAdmission.Core.Data;
using KreisAdmission.Core.Domain;
using Microsoft.EntityFrameworkCore;

namespace KreisAdmission.Core.Services;

public enum SeatState { Vacant, Allotted, Admitted }

/// <summary>One seat with its current state, flattened for reporting.</summary>
public sealed record SeatFact(
    int SeatId, int SchoolCode, string SchoolName, string District, string Division, string Category,
    char Gender, char Locality, string Group, string OriginalGroup, SeatState State, string? SubGroup,
    int? RoundId, int LeftCount, int NotJoinedCount)
{
    public bool Converted => Group != OriginalGroup;
}

public sealed class Tally
{
    public string Key { get; init; } = "";
    public string Label { get; init; } = "";
    public int Seats { get; set; }
    public int Allotted { get; set; }
    public int Admitted { get; set; }
    public int Vacant { get; set; }
    public int NotJoined { get; set; }
    public int Left { get; set; }
    /// <summary>Students still waiting after their round closed.</summary>
    public int Overdue { get; set; }
    public double FillPercent => Seats == 0 ? 0 : Math.Round(100.0 * Admitted / Seats, 1);

    public void Add(SeatFact f, bool overdue)
    {
        Seats++;
        switch (f.State)
        {
            case SeatState.Admitted: Admitted++; break;
            case SeatState.Allotted: Allotted++; if (overdue) Overdue++; break;
            default: Vacant++; break;
        }
        NotJoined += f.NotJoinedCount;
        Left += f.LeftCount;
    }
}

/// <summary>Seats of one kind in a school: category, gender, local/non-local and group.</summary>
public sealed record SeatKindRow(string Category, char Gender, char Locality, string Group, int Seats, int Admitted, int Allotted, int Vacant);

/// <summary>A special seat converted to regular: where it is, and from which tag to which.</summary>
public sealed record ConversionRow(int SchoolCode, string SchoolName, string District, string Division, int SeatNo,
    SeatCode From, SeatCode To, DateTime ConvertedAt, string? ConvertedBy, int? AfterRound);

public sealed record GroupReportRow(string District, string Division, string Group, int Seats, int Allotted, int Admitted, int Converted,
    IReadOnlyDictionary<string, int> AdmittedBySubGroup);

/// <summary>All figures are worked out from the seat records, so totals always agree with the detail.</summary>
public sealed class Reports(AdmissionDb db, TimeProvider clock)
{
    public DateOnly Today => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);

    public async Task<List<SeatFact>> FactsAsync(string year, AreaScope scope)
    {
        // Two flat reads, joined in memory. Asking the database about each seat's students one seat
        // at a time took over a minute for a full year (43,000 seats).
        // Extra seats (staff children, approved as exceptions) are outside the seat matrix and counted separately.
        var seats = await scope.Seats(db.Seats).Where(s => s.Year == year && !s.IsExtra)
            .Select(s => new
            {
                s.Id, s.SchoolCode, SchoolName = s.School!.Name, s.School.District, s.School.Division,
                s.Category, s.ScInternal, s.Gender, s.Locality, s.Group, s.OriginalGroup,
            })
            .ToListAsync();
        var allotments = (await scope.Seats(db.Seats).Where(s => s.Year == year && !s.IsExtra)
            .SelectMany(s => s.Allotments)
            .Select(a => new { a.SeatId, a.Id, a.Status, a.SubGroup, a.RoundId })
            .ToListAsync())
            .ToLookup(a => a.SeatId);
        return seats.Select(s =>
        {
            var list = allotments[s.Id];
            var holder = list.Where(a => a.Status is AllotmentStatus.Allotted or AllotmentStatus.Admitted).OrderBy(a => a.Id).FirstOrDefault();
            return new SeatFact(
                s.Id, s.SchoolCode, s.SchoolName, s.District, s.Division,
                s.Category == "SC" && s.ScInternal != null ? $"SC-{s.ScInternal}" : s.Category,
                s.Gender, s.Locality, s.Group, s.OriginalGroup,
                holder == null ? SeatState.Vacant : holder.Status == AllotmentStatus.Admitted ? SeatState.Admitted : SeatState.Allotted,
                holder?.SubGroup, holder?.RoundId,
                list.Count(a => a.Status == AllotmentStatus.Left),
                list.Count(a => a.Status is AllotmentStatus.NotReported or AllotmentStatus.Declined));
        }).ToList();
    }

    public async Task<HashSet<int>> ClosedRoundIdsAsync(string year)
    {
        var rounds = await db.Rounds.Where(r => r.Year == year).ToListAsync();
        return rounds.Where(r => r.IsClosedOn(Today)).Select(r => r.Id).ToHashSet();
    }

    public static List<Tally> TallyBy(IEnumerable<SeatFact> facts, Func<SeatFact, string> key, Func<SeatFact, string> label, ISet<int> closedRounds)
    {
        var d = new Dictionary<string, Tally>();
        foreach (var f in facts)
        {
            var k = key(f);
            if (!d.TryGetValue(k, out var t)) d[k] = t = new Tally { Key = k, Label = label(f) };
            t.Add(f, f.RoundId is { } r && closedRounds.Contains(r));
        }
        return d.Values.OrderBy(t => t.Label).ToList();
    }

    public static Tally Total(IEnumerable<SeatFact> facts, ISet<int> closedRounds, string label = "Total")
    {
        var t = new Tally { Key = "", Label = label };
        foreach (var f in facts) t.Add(f, f.RoundId is { } r && closedRounds.Contains(r));
        return t;
    }

    /// <summary>Seats and admissions by social category (rows) and REG / A–E (columns), like the district abstract.</summary>
    public static Dictionary<(string Category, string Group), Tally> CategoryByGroup(IEnumerable<SeatFact> facts, ISet<int> closedRounds)
    {
        var d = new Dictionary<(string, string), Tally>();
        foreach (var f in facts)
        {
            foreach (var key in new[] { (f.Category, f.OriginalGroup), (f.Category, "ALL"), ("ALL", f.OriginalGroup), ("ALL", "ALL") })
            {
                if (!d.TryGetValue(key, out var t)) d[key] = t = new Tally { Key = $"{key.Item1}/{key.Item2}" };
                t.Add(f, f.RoundId is { } r && closedRounds.Contains(r));
            }
        }
        return d;
    }

    /// <summary>Special category report: per district and group A–E, using the seat's original group so converted seats stay visible.</summary>
    public static List<GroupReportRow> SpecialGroupReport(IEnumerable<SeatFact> facts) =>
        facts.Where(f => f.OriginalGroup != SeatCode.Regular)
            .GroupBy(f => (f.District, f.Division, f.OriginalGroup))
            .Select(g => new GroupReportRow(g.Key.District, g.Key.Division, g.Key.OriginalGroup,
                g.Count(),
                g.Count(f => f.State != SeatState.Vacant && !f.Converted),
                g.Count(f => f.State == SeatState.Admitted && !f.Converted),
                g.Count(f => f.Converted),
                g.Where(f => f.State == SeatState.Admitted && !f.Converted && f.SubGroup != null)
                    .GroupBy(f => f.SubGroup!).ToDictionary(x => x.Key, x => x.Count())))
            .OrderBy(r => r.Division).ThenBy(r => r.District).ThenBy(r => r.Group).ToList();

    /// <summary>Seats grouped by kind (category, gender, local/non-local, group), with how many are filled.</summary>
    public static List<SeatKindRow> ByKind(IEnumerable<SeatFact> facts) => facts
        .GroupBy(f => (f.Category, f.Gender, f.Locality, f.Group))
        .Select(g => new SeatKindRow(g.Key.Category, g.Key.Gender, g.Key.Locality, g.Key.Group, g.Count(),
            g.Count(f => f.State == SeatState.Admitted), g.Count(f => f.State == SeatState.Allotted), g.Count(f => f.State == SeatState.Vacant)))
        .OrderBy(r => Array.IndexOf(Categories.ReportOrder, r.Category)).ThenBy(r => r.Group == SeatCode.Regular ? "" : r.Group)
        .ThenBy(r => r.Gender).ThenBy(r => r.Locality)
        .ToList();

    public async Task<List<ConversionRow>> ConversionsAsync(string year, AreaScope scope, int? school = null, string? district = null, string? division = null)
    {
        var q = scope.Seats(db.Seats).Where(s => s.Year == year && s.ConvertedAt != null);
        if (school is { } c) q = q.Where(s => s.SchoolCode == c);
        if (!string.IsNullOrEmpty(district)) q = q.Where(s => s.School!.District == district);
        if (!string.IsNullOrEmpty(division)) q = q.Where(s => s.School!.Division == division);
        var seats = await q.Include(s => s.School).OrderBy(s => s.SchoolCode).ThenBy(s => s.MatrixNo).ToListAsync();
        var numbers = await SeatNumbers.ForSchoolsAsync(db, year, seats.Select(s => s.SchoolCode).Distinct().ToList());
        return seats.Select(s => new ConversionRow(s.SchoolCode, s.School!.Name, s.School.District, s.School.Division, numbers[s.Id],
            s.OriginalCode ?? s.Code, s.Code, s.ConvertedAt!.Value, s.ConvertedBy, s.ConvertedAfterRound)).ToList();
    }
}
