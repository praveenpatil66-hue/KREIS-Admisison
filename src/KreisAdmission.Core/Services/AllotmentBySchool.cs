using KreisAdmission.Core.Data;
using KreisAdmission.Core.Domain;
using Microsoft.EntityFrameworkCore;

namespace KreisAdmission.Core.Services;

/// <summary>One school's line in the allotment-by-school report.</summary>
public sealed record SchoolAllotmentLine(int Code, string Name, string District, string Taluk, string SchoolCategory, string Type,
    int Seats, IReadOnlyDictionary<int, int> ByRound, int Held, int Admitted, int EmptyRegular, int EmptySpecial, decimal? LowestRegularMarks);

/// <summary>One kind of seat (seat tag) of a school: how many there are, how many are held, how many were re-tagged into it.</summary>
public sealed record SeatTagLine(SeatCode Code, int Seats, int Held, int Retagged)
{
    public int Empty => Math.Max(Seats - Held, 0);
}

/// <summary>One child allotted to a school in some round, and what happened to them.</summary>
public sealed record AllottedChildLine(int AllotmentId, int RoundId, string RoundName, string AllotmentNo, string Name, string? ApplicationNo,
    decimal? Marks, int? Rank, string Category, string? Claims, SeatCode Seat, int? OptionNo, int? OptionCount, AllotmentStatus Status);

public sealed record SchoolAllotmentDetail(School School, IReadOnlyList<SeatTagLine> Seats, IReadOnlyList<AllottedChildLine> Children);

public sealed record RoundHeading(int Id, string Name);

/// <summary>
/// How each school was allotted: per round, seats held and empty, and every child placed there. It only reads what the
/// website already stores (seats and allotments), held to the user's area.
/// </summary>
public sealed class AllotmentBySchool(AdmissionDb db)
{
    public async Task<(List<RoundHeading> Rounds, List<SchoolAllotmentLine> Lines)> SummaryAsync(string year, AreaScope scope,
        string? district = null, string? division = null)
    {
        var schools = scope.Schools(db.Schools);
        if (!string.IsNullOrEmpty(district)) schools = schools.Where(s => s.District == district);
        if (!string.IsNullOrEmpty(division)) schools = schools.Where(s => s.Division == division);
        var list = await schools.OrderBy(s => s.District).ThenBy(s => s.Taluk).ThenBy(s => s.Code).ToListAsync();
        var codes = list.Select(s => s.Code).ToList();

        var seats = await db.Seats.Where(s => s.Year == year && !s.IsExtra && codes.Contains(s.SchoolCode))
            .Select(s => new { s.Id, s.SchoolCode, s.Group }).ToListAsync();
        var allotments = await db.Allotments.Where(a => a.Year == year && !a.Seat!.IsExtra && codes.Contains(a.Seat.SchoolCode))
            .Select(a => new { a.SeatId, a.Seat!.SchoolCode, a.Seat.Group, a.RoundId, a.Status, Marks = (decimal?)a.KeaStudent!.Marks })
            .ToListAsync();
        var roundIds = allotments.Select(a => a.RoundId).Distinct().ToList();
        var rounds = await db.Rounds.Where(r => roundIds.Contains(r.Id)).OrderBy(r => r.Id)
            .Select(r => new RoundHeading(r.Id, r.Name)).ToListAsync();

        var seatsBySchool = seats.ToLookup(s => s.SchoolCode);
        var bySchool = allotments.ToLookup(a => a.SchoolCode);
        var lines = list.Select(s =>
        {
            var mine = bySchool[s.Code].ToList();
            var holding = mine.Where(a => a.Status is AllotmentStatus.Allotted or AllotmentStatus.Admitted).ToList();
            var heldSeats = holding.Select(a => a.SeatId).ToHashSet();
            var schoolSeats = seatsBySchool[s.Code].ToList();
            return new SchoolAllotmentLine(s.Code, s.Name, s.District, s.Taluk, s.SchoolCategory, s.Type, schoolSeats.Count,
                mine.GroupBy(a => a.RoundId).ToDictionary(g => g.Key, g => g.Count()),
                heldSeats.Count, holding.Count(a => a.Status == AllotmentStatus.Admitted),
                schoolSeats.Count(x => x.Group == SeatCode.Regular && !heldSeats.Contains(x.Id)),
                schoolSeats.Count(x => x.Group != SeatCode.Regular && !heldSeats.Contains(x.Id)),
                holding.Where(a => a.Group == SeatCode.Regular && a.Marks is not null).Min(a => a.Marks));
        }).ToList();
        return (rounds, lines);
    }

    /// <summary>One school's seats by tag and every child allotted there, in round order and then by rank. Null if outside the user's area.</summary>
    public async Task<SchoolAllotmentDetail?> DetailAsync(string year, AreaScope scope, int code)
    {
        var school = await scope.Schools(db.Schools).FirstOrDefaultAsync(s => s.Code == code);
        if (school is null) return null;
        var seats = await db.Seats.Where(s => s.Year == year && !s.IsExtra && s.SchoolCode == code).ToListAsync();
        var allotments = await db.Allotments.Where(a => a.Year == year && a.Seat!.SchoolCode == code && !a.Seat.IsExtra)
            .Include(a => a.Seat).Include(a => a.Round).Include(a => a.KeaStudent).Include(a => a.SpecialApplication)
            .ToListAsync();
        var held = allotments.Where(a => a.HoldsSeat).Select(a => a.SeatId).ToHashSet();
        var tags = seats.GroupBy(s => s.Code)
            .Select(g => new SeatTagLine(g.Key, g.Count(), g.Count(s => held.Contains(s.Id)), g.Count(s => s.OriginalCode is not null)))
            .OrderBy(t => t.Code.Group == SeatCode.Regular ? 0 : 1).ThenBy(t => t.Code.Group).ThenBy(t => t.Code.ToString(), StringComparer.Ordinal)
            .ToList();
        var children = allotments
            .OrderBy(a => a.RoundId).ThenBy(a => a.Seat!.Group == SeatCode.Regular ? 0 : 1).ThenBy(a => a.Rank ?? int.MaxValue).ThenBy(a => a.Id)
            .Select(a => new AllottedChildLine(a.Id, a.RoundId, a.Round?.Name ?? "", a.AllotmentNo, a.StudentName,
                a.KeaStudent?.ApplicationNo ?? a.SpecialApplication?.ApplicationNo, a.KeaStudent?.Marks, a.Rank,
                a.KeaStudent?.ReportCategory ?? (a.SpecialApplication is { } sp ? (sp.Category == "SC" && sp.ScInternal is not null ? $"SC-{sp.ScInternal}" : sp.Category) : ""),
                a.KeaStudent?.SpecialClaim ?? a.SpecialApplication?.Claims, a.Seat!.Code, a.OptionNo, a.OptionCount, a.Status))
            .ToList();
        return new SchoolAllotmentDetail(school, tags, children);
    }
}
