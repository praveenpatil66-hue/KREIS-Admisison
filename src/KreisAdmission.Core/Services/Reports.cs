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

public sealed record GroupReportRow(string District, string Division, string Group, int Seats, int Allotted, int Admitted, int Converted,
    IReadOnlyDictionary<string, int> AdmittedBySubGroup);

/// <summary>All figures are worked out from the seat records, so totals always agree with the detail.</summary>
public sealed class Reports(AdmissionDb db, TimeProvider clock)
{
    public DateOnly Today => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);

    public async Task<List<SeatFact>> FactsAsync(string year, AreaScope scope)
    {
        var raw = await scope.Seats(db.Seats).Where(s => s.Year == year)
            .Select(s => new
            {
                s.Id, s.SchoolCode, SchoolName = s.School!.Name, s.School.District, s.School.Division,
                s.Category, s.ScInternal, s.Gender, s.Locality, s.Group, s.OriginalGroup,
                Holder = s.Allotments
                    .Where(a => a.Status == AllotmentStatus.Allotted || a.Status == AllotmentStatus.Admitted)
                    .Select(a => new { a.Status, a.SubGroup, a.RoundId }).FirstOrDefault(),
                Left = s.Allotments.Count(a => a.Status == AllotmentStatus.Left),
                NotJoined = s.Allotments.Count(a => a.Status == AllotmentStatus.NotReported || a.Status == AllotmentStatus.Declined),
            })
            .ToListAsync();
        return raw.Select(s => new SeatFact(
            s.Id, s.SchoolCode, s.SchoolName, s.District, s.Division,
            s.Category == "SC" && s.ScInternal != null ? $"SC-{s.ScInternal}" : s.Category,
            s.Gender, s.Locality, s.Group, s.OriginalGroup,
            s.Holder == null ? SeatState.Vacant : s.Holder.Status == AllotmentStatus.Admitted ? SeatState.Admitted : SeatState.Allotted,
            s.Holder?.SubGroup, s.Holder?.RoundId, s.Left, s.NotJoined)).ToList();
    }

    public async Task<HashSet<int>> ClosedRoundIdsAsync(string year)
    {
        var rounds = await db.Rounds.Where(r => r.Year == year).ToListAsync();
        return rounds.Where(r => !r.IsOpenOn(Today) && Today > r.OpensOn).Select(r => r.Id).ToHashSet();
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
}
