using KreisAdmission.Core.Domain;

namespace KreisAdmission.Core.Allotting;

public sealed record EngineSchool(int Code, string District, string Taluk);

public sealed record EngineSeat(int Id, int School, string Category, string? ScInternal, char Gender, string Group, char Locality, int MatrixNo);

/// <summary>A seat the student already holds (admitted, asked for a higher option).</summary>
public sealed record EngineHolding(int AllotmentId, int SeatId, int OptionNo);

/// <param name="Rank">KEA rank within the student's district; null for a child who did not write the exam (they can take only special seats).</param>
/// <param name="SpecialOrder">Place in the district's queue for special seats (exam-takers by rank first, then by application time); null if the child claims no special group.</param>
/// <param name="SpecialGroups">Special groups claimed (A–E); a child may claim several and competes for the seats of each.</param>
public sealed record EngineStudent(
    int Id, int? Rank, char Gender, string Category, string? ScInternal, IReadOnlyList<string> SpecialGroups,
    string District, string Taluk, IReadOnlyList<int> Options, EngineHolding? Holding = null, int? SpecialOrder = null);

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
/// Merit allotment. Regular seats go in KEA rank order; special seats (groups A–E) go in the special order
/// (GO 27-04-2026: children who wrote the exam first, by rank, then the rest in the order their applications were received).
/// Each student gets the first school in their own list that still has a seat they can take. A child with a rank tries
/// regular seats in all their options first; a child who claims special groups then tries those groups' seats
/// (KREIS decision, 21-12-2026). A child with no rank (special register only) takes only special seats. Students who hold a seat and
/// asked for a higher option try only seats they rank above it in that same order (a child on a regular seat never moves to
/// a special seat), at other schools, and keep their seat if none is free; a seat they leave goes back into the same round.
/// <para>
/// Implemented as student-proposing deferred acceptance: each kind of seat ranks students by its own order (rank for
/// regular seats, special order for special seats), with the holder first on their own seat. With one common order this
/// gives exactly the rank-order result. Ranks are district-wise, which is sound because a student's options are all in
/// their own district, so only students of one district ever compete for a seat.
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
        public SortedSet<(int Priority, int Tier, int Order, int Id)> Held { get; } = new();
    }

    /// <param name="schools">Every school a student may name.</param>
    /// <param name="seats">Seats in play: vacant seats in the round's area, plus seats held by <paramref name="students"/> with a holding.</param>
    /// <param name="students">Students taking part.</param>
    /// <param name="inRound">Schools a student can be placed at in this round (a district round: that district's schools).</param>
    /// <param name="otherSpecialGroups">
    /// GO 27-04-2026: a special seat that no child of its own group takes goes to a special child of another group
    /// (same social category and gender). Children of the seat's own group always come first.
    /// </param>
    /// <param name="anyLocality">Local seats are open to non-local children too (the division round, where children come from other districts).</param>
    public static EngineResult Run(IReadOnlyCollection<EngineSchool> schools, IReadOnlyCollection<EngineSeat> seats,
        IReadOnlyCollection<EngineStudent> students, Func<int, bool> inRound, bool otherSpecialGroups = false, bool anyLocality = false)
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
            // Entries carry their section: 0 regular, 1 the child's own special groups, 2 other special groups.
            var all = new List<(SeatClass Class, int OptionNo, int Section)>();
            var anyInRound = false;
            void Add(IEnumerable<string> groups, int section)
            {
                for (var i = 0; i < st.Options.Count; i++)
                {
                    var code = st.Options[i];
                    if (!inRound(code) || !schoolByCode.TryGetValue(code, out var school)) continue;
                    anyInRound = true;
                    var local = anyLocality || (Same(school.District, st.District) && Same(school.Taluk, st.Taluk));
                    foreach (var group in groups)
                        foreach (var loc in local ? "LN" : "N")
                        {
                            // GM (general merit) seats are open to every child by merit (KREIS, 22-12-2026). A child tries the
                            // school's GM seat before a seat of their own category, so a reserved seat is left for the next child.
                            if (st.Category != SeatCode.GeneralMerit
                                && classes.TryGetValue(new ClassKey(code, SeatCode.GeneralMerit, null, st.Gender, group, loc), out var gm))
                                all.Add((gm, i + 1, section));
                            if (classes.TryGetValue(new ClassKey(code, st.Category, st.ScInternal, st.Gender, group, loc), out var c))
                                all.Add((c, i + 1, section));
                        }
                }
            }
            // KREIS decision (21-12-2026): a child with a KEA rank tries regular seats in all their options first;
            // a child who claims special groups then tries the seats of those groups, in all options.
            if (st.Rank is not null) Add([SeatCode.Regular], 0);
            if (IsSpecial(st)) Add(st.SpecialGroups, 1);
            // Seats of other special groups come after every seat of the child's own groups.
            if (otherSpecialGroups && IsSpecial(st))
                Add(AllSpecialGroups.Where(g => !st.SpecialGroups.Contains(g)), 2);
            if (all.Count == 0) reasons[st.Id] = anyInRound ? UnallottedReason.NoMatchingSeat : UnallottedReason.NoOptionInRound;
            var list = all.Select(e => (e.Class, e.OptionNo)).ToList();
            if (st.Holding is { } h && seatClass.TryGetValue(h.SeatId, out var own))
            {
                // A child who holds a seat and asked for a higher option moves only to a seat they rank above it, in the same
                // order as above: a regular seat at a higher option, or a special seat at a higher option if they hold a
                // special seat. A special seat never takes the place of a regular seat they hold. Other seats at their own
                // school are not offered.
                var ownSection = own.Key.Group == SeatCode.Regular ? 0 : st.SpecialGroups.Contains(own.Key.Group) ? 1 : 2;
                list = all.Where(e => e.Class.Key.School != own.Key.School &&
                                      (e.Section < ownSection || (e.Section == ownSection && e.OptionNo < h.OptionNo)))
                    .Select(e => (e.Class, e.OptionNo)).ToList();
                list.Add((own, h.OptionNo));
            }
            prefs[st.Id] = list;
        }

        var next = students.ToDictionary(s => s.Id, _ => 0);
        var placedIn = new Dictionary<int, (SeatClass Class, int OptionNo)>();
        var free = new Stack<int>(students.OrderByDescending(s => s.Rank ?? int.MaxValue).ThenByDescending(s => s.SpecialOrder ?? int.MaxValue).Select(s => s.Id));
        while (free.Count > 0)
        {
            var id = free.Pop();
            var st = byId[id];
            var list = prefs[id];
            while (next[id] < list.Count)
            {
                var (c, optionNo) = list[next[id]++];
                var order = c.Key.Group == SeatCode.Regular ? st.Rank ?? int.MaxValue : st.SpecialOrder ?? int.MaxValue;
                var tier = c.Key.Group == SeatCode.Regular || st.SpecialGroups.Contains(c.Key.Group) ? 0 : 1;
                var me = (c.Holders.Contains(id) ? 0 : 1, tier, order, id);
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
            foreach (var (_, _, _, id) in c.Held.Where(x => x.Priority != 0))
            {
                var seat = freeSeats.Dequeue();
                placements.Add(new Placement(id, seat.Id, seat.School, placedIn[id].OptionNo, byId[id].Holding?.AllotmentId));
            }
        }
        var unallotted = students.Where(s => !placedIn.ContainsKey(s.Id))
            .Select(s => s.Holding is null ? new Unallotted(s.Id, reasons.GetValueOrDefault(s.Id, UnallottedReason.AllTaken)) : null)
            .Where(u => u is not null).Select(u => u!).ToList();
        kept.AddRange(students.Where(s => s.Holding is not null && !placedIn.ContainsKey(s.Id)).Select(s => s.Id));
        int Sort1(int id) => byId[id].Rank ?? int.MaxValue;
        int Sort2(int id) => byId[id].SpecialOrder ?? int.MaxValue;
        return new EngineResult(placements.OrderBy(p => Sort1(p.StudentId)).ThenBy(p => Sort2(p.StudentId)).ToList(),
            unallotted.OrderBy(u => Sort1(u.StudentId)).ThenBy(u => Sort2(u.StudentId)).ToList(), kept);
    }

    private static readonly string[] AllSpecialGroups = ["A", "B", "C", "D", "E"];

    private static bool IsSpecial(EngineStudent st) => st.SpecialOrder is not null && st.SpecialGroups.Count > 0;

    private static bool Same(string a, string b) =>
        string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
