using KreisAdmission.Core.Domain;

namespace KreisAdmission.Core.Allotting;

public sealed record EngineSchool(int Code, string District, string Taluk);

public sealed record EngineSeat(int Id, int School, string Category, string? ScInternal, char Gender, string Group, char Locality, int MatrixNo);

/// <summary>A seat the student already holds (admitted, asked for a higher option).</summary>
public sealed record EngineHolding(int AllotmentId, int SeatId, int OptionNo);

public sealed record EngineStudent(
    int Id, int Rank, char Gender, string Category, string? ScInternal, string? SpecialGroup,
    string District, string Taluk, IReadOnlyList<int> Options, EngineHolding? Holding = null);

/// <summary>The student gets <see cref="SeatId"/>; <see cref="OptionNo"/> is its place in their list (1 = first choice).</summary>
public sealed record Placement(int StudentId, int SeatId, int School, int OptionNo, int? MovedFromAllotmentId);

public static class UnallottedReason
{
    /// <summary>None of the student's options is in this round (district round: no option in the district).</summary>
    public const string NoOptionInRound = "NoOptionInRound";
    /// <summary>No option has a seat of the student's category, gender, locality and special group.</summary>
    public const string NoMatchingSeat = "NoMatchingSeat";
    /// <summary>Matching seats exist, but better-ranked students took them all.</summary>
    public const string AllTaken = "AllTaken";
}

public sealed record Unallotted(int StudentId, string Reason);

public sealed record EngineResult(IReadOnlyList<Placement> Placements, IReadOnlyList<Unallotted> Unallotted, IReadOnlyList<int> KeptSeat);

/// <summary>
/// Merit allotment. Students are served in KEA rank order; each gets the first school in their own list that
/// still has a seat they can take. Students who hold a seat and asked for a higher option try only schools above
/// it and keep their seat if none is free; a seat they leave goes back into the same round.
/// <para>
/// Implemented as student-proposing deferred acceptance with KEA rank as every seat's priority and the holder
/// first on their own seat. With one common merit order this gives exactly the rank-order result, and the
/// seats freed by upgrades are re-offered until no better-ranked student could take a seat a worse-ranked one got.
/// </para>
/// </summary>
public static class MeritEngine
{
    private readonly record struct ClassKey(int School, string Category, string? Sc, char Gender, string Group, char Locality);

    private sealed class SeatClass(ClassKey key)
    {
        public ClassKey Key { get; } = key;
        public List<EngineSeat> Seats { get; } = [];
        public HashSet<int> Holders { get; } = [];
        /// <summary>Tentatively accepted students, worst last.</summary>
        public SortedSet<(int Priority, int Rank, int Id)> Held { get; } = new();
    }

    /// <param name="schools">Every school a student may name.</param>
    /// <param name="seats">Seats in play: vacant seats in the round's area, plus seats held by <paramref name="students"/> with a holding.</param>
    /// <param name="students">Students taking part.</param>
    /// <param name="inRound">Schools a student can be placed at in this round (a district round: that district's schools).</param>
    /// <param name="specialMayTakeRegular">Students who claim a special category may also take regular seats (after special seats were converted).</param>
    public static EngineResult Run(IReadOnlyCollection<EngineSchool> schools, IReadOnlyCollection<EngineSeat> seats,
        IReadOnlyCollection<EngineStudent> students, Func<int, bool> inRound, bool specialMayTakeRegular)
    {
        var schoolByCode = schools.ToDictionary(s => s.Code);
        var classes = new Dictionary<ClassKey, SeatClass>();
        var seatClass = new Dictionary<int, SeatClass>();
        foreach (var s in seats.OrderBy(s => s.School).ThenBy(s => s.MatrixNo))
        {
            var key = new ClassKey(s.School, s.Category, s.ScInternal, s.Gender, s.Group, s.Locality);
            if (!classes.TryGetValue(key, out var c)) classes[key] = c = new SeatClass(key);
            c.Seats.Add(s);
            seatClass[s.Id] = c;
        }
        var byId = students.ToDictionary(s => s.Id);
        foreach (var st in students)
            if (st.Holding is { } h && seatClass.TryGetValue(h.SeatId, out var hc)) hc.Holders.Add(st.Id);

        // Each student's list of seat classes, best first; a holder's own class comes last.
        var prefs = new Dictionary<int, List<(SeatClass Class, int OptionNo)>>();
        var reasons = new Dictionary<int, string>();
        foreach (var st in students)
        {
            var list = new List<(SeatClass, int)>();
            var limit = st.Holding?.OptionNo - 1 ?? st.Options.Count;
            var anyInRound = false;
            for (var i = 0; i < Math.Min(limit, st.Options.Count); i++)
            {
                var code = st.Options[i];
                if (!inRound(code) || !schoolByCode.TryGetValue(code, out var school)) continue;
                anyInRound = true;
                var local = Same(school.District, st.District) && Same(school.Taluk, st.Taluk);
                foreach (var group in Groups(st, specialMayTakeRegular))
                    foreach (var loc in local ? "LN" : "N")
                        if (classes.TryGetValue(new ClassKey(code, st.Category, st.ScInternal, st.Gender, group, loc), out var c))
                            list.Add((c, i + 1));
            }
            if (list.Count == 0) reasons[st.Id] = anyInRound ? UnallottedReason.NoMatchingSeat : UnallottedReason.NoOptionInRound;
            if (st.Holding is { } h && seatClass.TryGetValue(h.SeatId, out var own)) list.Add((own, h.OptionNo));
            prefs[st.Id] = list;
        }

        var next = students.ToDictionary(s => s.Id, _ => 0);
        var placedIn = new Dictionary<int, (SeatClass Class, int OptionNo)>();
        var free = new Stack<int>(students.OrderByDescending(s => s.Rank).Select(s => s.Id));
        while (free.Count > 0)
        {
            var id = free.Pop();
            var st = byId[id];
            var list = prefs[id];
            while (next[id] < list.Count)
            {
                var (c, optionNo) = list[next[id]++];
                var me = (c.Holders.Contains(id) ? 0 : 1, st.Rank, id);
                if (c.Held.Count < c.Seats.Count)
                {
                    c.Held.Add(me);
                    placedIn[id] = (c, optionNo);
                    break;
                }
                var worst = c.Held.Max;
                if (me.CompareTo(worst) < 0)
                {
                    c.Held.Remove(worst);
                    placedIn.Remove(worst.Id);
                    free.Push(worst.Id);
                    c.Held.Add(me);
                    placedIn[id] = (c, optionNo);
                    break;
                }
            }
            if (!placedIn.ContainsKey(id) && !reasons.ContainsKey(id)) reasons[id] = UnallottedReason.AllTaken;
            if (placedIn.ContainsKey(id)) reasons.Remove(id);
        }

        // Give out the actual seats: a holder who stayed keeps their own seat; others take the lowest-numbered free seats.
        var placements = new List<Placement>();
        var kept = new List<int>();
        foreach (var c in classes.Values.Where(c => c.Held.Count > 0))
        {
            var stayers = c.Held.Where(x => x.Priority == 0).Select(x => x.Id).ToHashSet();
            var taken = stayers.Select(id => byId[id].Holding!.SeatId).ToHashSet();
            var freeSeats = new Queue<EngineSeat>(c.Seats.Where(s => !taken.Contains(s.Id)));
            kept.AddRange(stayers);
            foreach (var (_, _, id) in c.Held.Where(x => x.Priority != 0))
            {
                var seat = freeSeats.Dequeue();
                placements.Add(new Placement(id, seat.Id, seat.School, placedIn[id].OptionNo, byId[id].Holding?.AllotmentId));
            }
        }
        var unallotted = students.Where(s => !placedIn.ContainsKey(s.Id))
            .Select(s => s.Holding is null ? new Unallotted(s.Id, reasons.GetValueOrDefault(s.Id, UnallottedReason.AllTaken)) : null)
            .Where(u => u is not null).Select(u => u!).ToList();
        kept.AddRange(students.Where(s => s.Holding is not null && !placedIn.ContainsKey(s.Id)).Select(s => s.Id));
        return new EngineResult(placements.OrderBy(p => byId[p.StudentId].Rank).ToList(),
            unallotted.OrderBy(u => byId[u.StudentId].Rank).ToList(), kept);
    }

    private static IEnumerable<string> Groups(EngineStudent st, bool specialMayTakeRegular)
    {
        if (st.SpecialGroup is null) { yield return SeatCode.Regular; yield break; }
        yield return st.SpecialGroup;
        if (specialMayTakeRegular) yield return SeatCode.Regular;
    }

    private static bool Same(string a, string b) =>
        string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
