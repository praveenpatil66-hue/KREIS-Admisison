using System.Diagnostics;
using KreisAdmission.Core.Allotting;
using KreisAdmission.Core.Domain;

namespace KreisAdmission.Tests;

/// <summary>The merit engine on its own, without a database.</summary>
public class MeritEngineTests
{
    private static readonly EngineSchool X = new(1, "BAGALKOTE", "MUDHOL");
    private static readonly EngineSchool Y = new(2, "BAGALKOTE", "JAMAKHANDI");
    private static readonly EngineSchool[] Schools = [X, Y];
    private static int _seatId;

    private static EngineSeat Seat(EngineSchool s, string code, int no = 1)
    {
        var c = SeatCode.Parse(code);
        return new EngineSeat(++_seatId, s.Code, c.Category, c.ScInternal, c.Gender, c.Group, c.Locality, no);
    }

    private static EngineStudent Kid(int id, int rank, string cat = "2A", char g = 'M', string taluk = "MUDHOL", string? special = null,
        int[]? options = null, EngineHolding? holding = null)
    {
        var sc = cat.StartsWith("SC-") ? cat[3..] : null;
        return new EngineStudent(id, rank, g, sc is null ? cat : "SC", sc, special is null ? [] : [special], "BAGALKOTE", taluk, options ?? [1, 2], holding,
            special is null ? null : rank);
    }

    private static EngineResult Run(IEnumerable<EngineSeat> seats, IEnumerable<EngineStudent> kids, bool otherGroups = false) =>
        MeritEngine.Run(Schools, seats.ToList(), kids.ToList(), _ => true, otherGroups);

    [Fact]
    public void Better_rank_gets_the_seat_and_the_other_gets_the_next_option()
    {
        var r = Run([Seat(X, "2AM_REG_N"), Seat(Y, "2AM_REG_N")], [Kid(1, rank: 20), Kid(2, rank: 10)]);
        Assert.Equal(1, r.Placements.Single(p => p.StudentId == 2).School);
        var other = r.Placements.Single(p => p.StudentId == 1);
        Assert.Equal((2, 2), (other.School, other.OptionNo));
    }

    [Fact]
    public void Worse_rank_without_a_seat_left_is_unallotted_with_reason()
    {
        var r = Run([Seat(X, "2AM_REG_N")], [Kid(1, rank: 1, options: [1]), Kid(2, rank: 2, options: [1])]);
        Assert.Equal(UnallottedReason.AllTaken, r.Unallotted.Single().Reason);
        Assert.Equal(2, r.Unallotted.Single().StudentId);
    }

    [Fact]
    public void Category_and_gender_must_match()
    {
        var seats = new[] { Seat(X, "3AM_REG_N"), Seat(X, "2AF_REG_N") };
        var r = Run(seats, [Kid(1, 1, cat: "2A", g: 'M', options: [1]), Kid(2, 2, cat: "3A", g: 'M', options: [1]), Kid(3, 3, cat: "2A", g: 'F', options: [1])]);
        Assert.Equal(UnallottedReason.NoMatchingSeat, r.Unallotted.Single().Reason);
        Assert.Equal(1, r.Unallotted.Single().StudentId); // 2A boy: a 3A boys' seat and a 2A girls' seat, neither his
        Assert.Equal(seats[0].Id, r.Placements.Single(p => p.StudentId == 2).SeatId);
        Assert.Equal(seats[1].Id, r.Placements.Single(p => p.StudentId == 3).SeatId);
    }

    [Fact]
    public void A_GM_seat_is_open_to_every_child_by_merit_and_leaves_the_reserved_seat_for_the_next_child()
    {
        // KREIS, 22-12-2026: GM seats go by merit to children of any category.
        var gm = Seat(X, "GMM_REG_N"); var twoA = Seat(X, "2AM_REG_N");
        var r = Run([gm, twoA], [Kid(1, 1, cat: "2A", options: [1]), Kid(2, 2, cat: "2A", options: [1]), Kid(3, 3, cat: "GM", options: [1])]);
        Assert.Equal(gm.Id, r.Placements.Single(p => p.StudentId == 1).SeatId);   // best 2A child takes the GM seat
        Assert.Equal(twoA.Id, r.Placements.Single(p => p.StudentId == 2).SeatId); // so the 2A seat is still there for the next 2A child
        Assert.Equal(3, r.Unallotted.Single().StudentId);                          // the GM child ranks below both
    }

    [Fact]
    public void A_GM_seat_still_follows_gender_and_locality()
    {
        var r = Run([Seat(X, "GMF_REG_N"), Seat(X, "GMM_REG_L")], [Kid(1, 1, cat: "SC-A", g: 'M', taluk: "JAMAKHANDI", options: [1])]);
        Assert.Equal(UnallottedReason.NoMatchingSeat, r.Unallotted.Single().Reason);
    }

    [Fact]
    public void A_special_GM_seat_is_open_to_special_children_of_its_group_of_any_category()
    {
        var gmC = Seat(X, "GMMCN");
        var r = Run([gmC], [Kid(1, 5, cat: "ST", special: "C", options: [1])]);
        Assert.Equal(gmC.Id, r.Placements.Single().SeatId);
    }

    [Fact]
    public void SC_internal_reservations_are_separate()
    {
        var r = Run([Seat(X, "SCAM_REG_N")], [Kid(1, 1, cat: "SC-B", options: [1]), Kid(2, 2, cat: "SC-A", options: [1])]);
        Assert.Equal(2, r.Placements.Single().StudentId);
    }

    [Fact]
    public void Local_seats_only_for_students_of_the_schools_taluk_who_get_a_local_seat_first()
    {
        var local = Seat(X, "2AM_REG_L");
        var nonLocal = Seat(X, "2AM_REG_N", 2);
        // Jamakhandi student ranks first but can take only the non-local seat at a Mudhol school.
        var r = Run([local, nonLocal], [Kid(1, 1, taluk: "JAMAKHANDI", options: [1]), Kid(2, 2, taluk: "MUDHOL", options: [1])]);
        Assert.Equal(nonLocal.Id, r.Placements.Single(p => p.StudentId == 1).SeatId);
        Assert.Equal(local.Id, r.Placements.Single(p => p.StudentId == 2).SeatId);

        // A local student alone takes the local seat, leaving the non-local one for other taluks.
        var r2 = Run([local, nonLocal], [Kid(3, 1, taluk: "MUDHOL", options: [1])]);
        Assert.Equal(local.Id, r2.Placements.Single().SeatId);

        // A student from another taluk cannot take a local seat at all.
        var r3 = Run([local], [Kid(4, 1, taluk: "JAMAKHANDI", options: [1])]);
        Assert.Equal(UnallottedReason.NoMatchingSeat, r3.Unallotted.Single().Reason);
    }

    [Fact]
    public void A_special_claimant_with_a_rank_tries_regular_seats_first_then_special_seats()
    {
        var special = Seat(X, "2AMCN");
        var regular = Seat(X, "2AM_REG_N", 2);
        // KREIS decision (21-12-2026): regular first, then the claimed special group.
        var r = Run([special, regular], [Kid(1, 1, special: "C", options: [1]), Kid(2, 2, special: "C", options: [1]), Kid(3, 3, options: [1])]);
        Assert.Equal(regular.Id, r.Placements.Single(p => p.StudentId == 1).SeatId);  // best rank: regular seat
        Assert.Equal(special.Id, r.Placements.Single(p => p.StudentId == 2).SeatId);  // regular gone: uses the claim
        Assert.Contains(r.Unallotted, u => u.StudentId == 3);                          // no claim: never a special seat

        // Regular seats in every option come before special seats: option 2's regular seat beats option 1's special seat.
        var y = new EngineSchool(2, "BAGALKOTE", "MUDHOL");
        var special1 = Seat(X, "2AMCN");
        var regular2 = new EngineSeat(99, 2, "2A", null, 'M', SeatCode.Regular, 'N', 1);
        var r2 = MeritEngine.Run([X, y], [special1, regular2], [Kid(1, 1, special: "C", options: [1, 2])], _ => true);
        Assert.Equal(regular2.Id, r2.Placements.Single().SeatId);
        Assert.Equal(2, r2.Placements.Single().OptionNo);

        // A child with no KEA rank (special register only) takes only special seats.
        var noRank = new EngineStudent(5, null, 'M', "2A", null, ["C"], "BAGALKOTE", "MUDHOL", [1], null, 1);
        Assert.Equal(special.Id, Run([special, regular], [noRank]).Placements.Single().SeatId);
    }

    [Fact]
    public void A_special_seat_no_child_of_its_group_takes_goes_to_another_special_group_of_the_same_category_and_gender()
    {
        var aSeat = Seat(X, "2AMAN");
        // Only in district rounds: in a state round the A seat stays empty.
        Assert.Empty(Run([aSeat], [Kid(1, 1, special: "C", options: [1])]).Placements);
        var r = Run([aSeat], [Kid(1, 1, special: "C", options: [1])], otherGroups: true);
        Assert.Equal(aSeat.Id, r.Placements.Single().SeatId);

        // A child of the seat's own group comes first, even with a later place in the special order.
        var r2 = Run([aSeat], [Kid(1, 1, special: "C", options: [1]), Kid(2, 9, special: "A", options: [1])], otherGroups: true);
        Assert.Equal(2, r2.Placements.Single().StudentId);

        // A child's own group anywhere in their list comes before another group's seat at a better option.
        var cSeat = Seat(Y, "2AMCN");
        var r3 = Run([aSeat, cSeat], [Kid(1, 1, special: "C", options: [1, 2])], otherGroups: true);
        Assert.Equal(cSeat.Id, r3.Placements.Single().SeatId);

        // Social category and gender still have to match; children without a claim never take special seats.
        Assert.Empty(Run([aSeat], [Kid(1, 1, cat: "3B", special: "C", options: [1]), Kid(2, 2, g: 'F', special: "C", options: [1]), Kid(3, 3, options: [1])],
            otherGroups: true).Placements);
    }

    [Fact]
    public void Upgrade_moves_to_a_higher_option_and_frees_the_old_seat_in_the_same_round()
    {
        var x = Seat(X, "2AM_REG_N");
        var y = Seat(Y, "2AM_REG_N");
        var upgrader = Kid(1, rank: 2, options: [1, 2], holding: new EngineHolding(99, y.Id, 2));
        var r = Run([x, y], [upgrader, Kid(2, rank: 3, options: [2])]);
        var moved = r.Placements.Single(p => p.StudentId == 1);
        Assert.Equal((x.Id, 99), (moved.SeatId, moved.MovedFromAllotmentId));
        Assert.Equal(y.Id, r.Placements.Single(p => p.StudentId == 2).SeatId);
    }

    [Fact]
    public void Upgrader_keeps_their_seat_when_no_higher_seat_is_free()
    {
        var x = Seat(X, "2AM_REG_N");
        var y = Seat(Y, "2AM_REG_N");
        var upgrader = Kid(1, rank: 5, options: [1, 2], holding: new EngineHolding(99, y.Id, 2));
        var r = Run([x, y], [upgrader, Kid(2, rank: 1, options: [1, 2]), Kid(3, rank: 2, options: [2])]);
        Assert.Contains(1, r.KeptSeat);
        Assert.DoesNotContain(r.Placements, p => p.SeatId == y.Id);   // nobody else gets the upgrader's seat
        Assert.Equal(x.Id, r.Placements.Single(p => p.StudentId == 2).SeatId);
        Assert.Contains(r.Unallotted, u => u.StudentId == 3);
    }

    [Fact]
    public void Upgrader_never_moves_down_or_sideways()
    {
        var x = Seat(X, "2AM_REG_N");
        var y = Seat(Y, "2AM_REG_N");
        var upgrader = Kid(1, rank: 1, options: [1, 2], holding: new EngineHolding(99, x.Id, 1));
        var r = Run([x, y], [upgrader]);
        Assert.Empty(r.Placements);
        Assert.Contains(1, r.KeptSeat);
    }

    [Fact]
    public void Upgrader_on_a_regular_seat_never_moves_to_a_special_seat_at_a_higher_option()
    {
        // Found in the Belagavi demo: regular seats in all options come before special seats, so a special seat at
        // option 1 is worse for the child than the regular seat they hold at option 2. They keep it, and it is not lost.
        var spl = Seat(X, "2AMCN");
        var reg = Seat(Y, "2AM_REG_N");
        var u = Kid(1, rank: 1, special: "C", options: [1, 2], holding: new EngineHolding(99, reg.Id, 2));
        var r = Run([spl, reg], [u, Kid(2, rank: 2, options: [2])]);
        Assert.Contains(1, r.KeptSeat);
        Assert.DoesNotContain(r.Placements, p => p.StudentId == 1);
        Assert.Contains(r.Unallotted, z => z.StudentId == 2);
    }

    [Fact]
    public void Upgrader_on_a_special_seat_moves_to_a_regular_seat_at_a_lower_option()
    {
        // The child holds a special seat at option 1; a regular seat at option 2 comes first in their order.
        var spl = Seat(X, "2AMCN");
        var reg = Seat(Y, "2AM_REG_N");
        var u = Kid(1, rank: 1, special: "C", options: [1, 2], holding: new EngineHolding(99, spl.Id, 1));
        var r = Run([spl, reg], [u]);
        Assert.Equal(reg.Id, r.Placements.Single(p => p.StudentId == 1).SeatId);
    }

    [Fact]
    public void Seat_freed_by_an_upgrade_goes_to_the_best_ranked_student_who_wants_it()
    {
        // B (rank 1) wants Y first, which is full: its only seat is held by upgrader U (rank 3), who wants X.
        // U moves to X; B, ranked better than C, must get Y even though B was looked at before U moved.
        var x = Seat(X, "2AM_REG_N");
        var y = Seat(Y, "2AM_REG_N");
        var u = Kid(1, rank: 3, options: [1, 2], holding: new EngineHolding(99, y.Id, 2));
        var b = Kid(2, rank: 1, options: [2]);
        var c = Kid(3, rank: 2, options: [2]);
        var r = Run([x, y], [u, b, c]);
        Assert.Equal(x.Id, r.Placements.Single(p => p.StudentId == 1).SeatId);
        Assert.Equal(y.Id, r.Placements.Single(p => p.StudentId == 2).SeatId);
        Assert.Contains(r.Unallotted, z => z.StudentId == 3);
    }

    [Fact]
    public void District_round_uses_only_the_districts_schools()
    {
        var r = MeritEngine.Run(Schools, [Seat(X, "2AM_REG_N"), Seat(Y, "2AM_REG_N")], [Kid(1, 1, options: [1, 2])], code => code == 2, false);
        Assert.Equal((2, 2), (r.Placements.Single().School, r.Placements.Single().OptionNo));
        var none = MeritEngine.Run(Schools, [Seat(X, "2AM_REG_N")], [Kid(1, 1, options: [1])], code => code == 2, false);
        Assert.Equal(UnallottedReason.NoOptionInRound, none.Unallotted.Single().Reason);
    }

    // ---- Large random runs, checked against a plain rank-order allotment ----

    private static (List<EngineSchool>, List<EngineSeat>, List<EngineStudent>) Random(int schools, int seatsPerSchool, int students, int seed)
    {
        var rnd = new Random(seed);
        var cats = new[] { "2A", "2B", "3A", "3B", "C1", "GM", "SC-A", "SC-B", "SC-C", "ST" };
        var taluks = new[] { "T1", "T2", "T3", "T4" };
        var schoolList = Enumerable.Range(1, schools).Select(i => new EngineSchool(i, "D", taluks[i % taluks.Length])).ToList();
        var seats = new List<EngineSeat>();
        var id = 0;
        foreach (var s in schoolList)
            for (var n = 1; n <= seatsPerSchool; n++)
            {
                var cat = cats[rnd.Next(cats.Length)];
                var group = rnd.Next(2) == 0 ? SeatCode.Regular : Categories.Groups[rnd.Next(5)];
                seats.Add(new EngineSeat(++id, s.Code, cat.StartsWith("SC") ? "SC" : cat, cat.StartsWith("SC-") ? cat[3..] : null,
                    rnd.Next(2) == 0 ? 'M' : 'F', group, rnd.Next(2) == 0 ? 'L' : 'N', n));
            }
        var ranks = Enumerable.Range(1, students).OrderBy(_ => rnd.Next()).ToArray();
        var kids = Enumerable.Range(1, students).Select(i =>
        {
            var cat = cats[rnd.Next(cats.Length)];
            var options = Enumerable.Range(0, 5).Select(_ => rnd.Next(1, schools + 1)).Distinct().ToList();
            var special = rnd.Next(4) == 0 ? Categories.Groups[rnd.Next(5)] : null;
            return new EngineStudent(i, ranks[i - 1], rnd.Next(2) == 0 ? 'M' : 'F', cat.StartsWith("SC") ? "SC" : cat, cat.StartsWith("SC-") ? cat[3..] : null,
                special is null ? [] : [special], "D", taluks[rnd.Next(taluks.Length)], options, null, special is null ? null : ranks[i - 1]);
        }).ToList();
        return (schoolList, seats, kids);
    }

    private static bool Fits(EngineStudent k, EngineSeat s, EngineSchool school) =>
        (s.Category == SeatCode.GeneralMerit || (s.Category == k.Category && s.ScInternal == k.ScInternal)) && s.Gender == k.Gender &&
        (s.Group == SeatCode.Regular || k.SpecialGroups.Contains(s.Group)) && (s.Locality == 'N' || school.Taluk == k.Taluk);

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Result_equals_plain_rank_order_allotment_and_no_seat_is_given_twice(int seed)
    {
        var (schools, seats, kids) = Random(60, 30, 2500, seed);
        var r = MeritEngine.Run(schools, seats, kids, _ => true, false);

        Assert.Equal(r.Placements.Count, r.Placements.Select(p => p.SeatId).Distinct().Count());
        Assert.Equal(kids.Count, r.Placements.Count + r.Unallotted.Count);

        // Plain rank order: each student, best rank first, takes the first option with a regular seat that fits
        // (at each school a local seat first, and a GM seat before a seat of their own category);
        // a special claimant with none then takes the first option with a seat of their group.
        var byId = schools.ToDictionary(s => s.Code);
        var free = seats.ToList();
        var expected = new Dictionary<int, int>();
        foreach (var k in kids.OrderBy(k => k.Rank))
            foreach (var group in k.SpecialGroups.Prepend(SeatCode.Regular))
            {
                foreach (var o in k.Options)
                {
                    var seat = free.Where(s => s.School == o && s.Group == group && Fits(k, s, byId[o])).OrderBy(s => s.Locality == 'L' ? 0 : 1).ThenBy(s => s.Category == SeatCode.GeneralMerit ? 0 : 1).ThenBy(s => s.MatrixNo).FirstOrDefault();
                    if (seat is null) continue;
                    free.Remove(seat);
                    expected[k.Id] = o;
                    break;
                }
                if (expected.ContainsKey(k.Id)) break;
            }
        Assert.Equal(expected.OrderBy(e => e.Key), r.Placements.ToDictionary(p => p.StudentId, p => p.School).OrderBy(e => e.Key));
        foreach (var p in r.Placements)
        {
            var k = kids.Single(x => x.Id == p.StudentId);
            Assert.True(Fits(k, seats.Single(s => s.Id == p.SeatId), byId[p.School]));
            Assert.Equal(k.Options[p.OptionNo - 1], p.School);
        }
    }

    [Fact]
    public void Real_size_run_finishes_well_within_a_minute()
    {
        var (schools, seats, kids) = Random(874, 50, 41_000, 7);
        var sw = Stopwatch.StartNew();
        var r = MeritEngine.Run(schools, seats, kids, _ => true, false);
        sw.Stop();
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(60), $"took {sw.Elapsed}");
        Assert.True(r.Placements.Count > 1000);
    }
}
