using KreisAdmission.Core.Allotting;
using KreisAdmission.Core.Domain;
using KreisAdmission.Core.Import;
using KreisAdmission.Core.Services;
using Microsoft.EntityFrameworkCore;
using static KreisAdmission.Tests.AllotmentRunnerTests;

namespace KreisAdmission.Tests;

/// <summary>
/// The GO rules: district-wise KEA ranks, the special-category register, GO 12-11-2021 para 10 seat conversion
/// and staff children's extra seats. Seed seats: school 101 (Bagalkote, co-education) 2AM_REG_L, SCAF_REG_N, STMAL, GMFCL;
/// school 202 (Mysuru, girls) C1F_REG_L ×2, SCBFEL, 3BFDN. All made-up.
/// </summary>
public class GoRulesTests
{
    public sealed record S(string No, string Received, string Name, string Gender, string Category, string Claims, string District,
        string Taluk, string Verified, string? Kea, params int[] Options);

    public static Sheet SpecialSheet(params S[] rows) => new()
    {
        Name = "special",
        Headers = ["APPLICATION NO", "RECEIVED ON", "STUDENT NAME", "GENDER", "CATEGORY", "SPECIAL CATEGORY", "DISTRICT", "TALUK", "DOCUMENTS VERIFIED",
            "KEA APPLICATION NO", "OPTION 1", "OPTION 2"],
        Rows = rows.Select((r, i) => new SheetRow(i + 2,
        [
            r.No, r.Received, r.Name, r.Gender, r.Category, r.Claims, r.District, r.Taluk, r.Verified, r.Kea ?? "",
            r.Options.Length > 0 ? r.Options[0].ToString() : "", r.Options.Length > 1 ? r.Options[1].ToString() : "",
        ])).ToList(),
    };

    private static async Task ImportKeaAsync(TestDb t, params K[] rows)
    {
        var file = KeaImport.Parse(KeaSheet(rows));
        await KeaImport.CheckAgainstDbAsync(t.Db, file, TestDb.Year);
        Assert.Empty(file.Errors);
        await KeaImport.SaveAsync(t.Db, file, TestDb.Year, "ho", "kea.csv", t.Clock.Now.UtcDateTime);
    }

    private static async Task ImportSpecialAsync(TestDb t, params S[] rows)
    {
        var file = SpecialImport.Parse(SpecialSheet(rows));
        await SpecialImport.CheckAgainstDbAsync(t.Db, file, TestDb.Year);
        Assert.Empty(file.Errors);
        await SpecialImport.SaveAsync(t.Db, file, TestDb.Year, "ho", "special.csv", t.Clock.Now.UtcDateTime);
    }

    private static AllotmentRunner Runner(TestDb t) => new(t.Db, t.Clock);
    private static GoConversion Go(TestDb t) => new(t.Db, t.Clock, Runner(t));
    private static readonly RunRequest State = new(TestDb.Year, RoundKind.State);

    private static async Task<RunPreview> RoundAsync(TestDb t)
    {
        var p = await Runner(t).PreviewAsync(State, TestDb.HeadOffice);
        if (p.Allotted.Count > 0) await Runner(t).ConfirmAsync(State, p.Fingerprint, null, t.Today, t.Today.AddDays(7), TestDb.HeadOffice);
        return p;
    }

    // ---- KEA list ----

    [Fact]
    public void Kea_ranks_are_district_wise()
    {
        var file = KeaImport.Parse(KeaSheet(
            new K("A1", 1, "ANU", "F", "C1", "MYSURU", "TALUK", null, 202),
            new K("B1", 1, "ARJUN", "M", "2A", "BAGALKOTE", "TALUK", null, 101)));
        Assert.Empty(file.Errors);
    }

    [Fact]
    public async Task Kea_options_outside_the_students_district_are_refused()
    {
        using var t = new TestDb();
        await t.SeedAsync();
        var file = KeaImport.Parse(KeaSheet(new K("B1", 1, "ARJUN", "M", "2A", "BAGALKOTE", "TALUK", null, 101, 202)));
        await KeaImport.CheckAgainstDbAsync(t.Db, file, TestDb.Year);
        Assert.Contains(file.Errors, e => e.Message.Contains("outside the student's district"));
    }

    [Fact]
    public void Kea_student_can_claim_several_special_categories()
    {
        var file = KeaImport.Parse(KeaSheet(
            new K("A1", 1, "ANU", "F", "C1", "MYSURU", "TALUK", "C1, D1", 202),
            new K("A2", 2, "BINDU", "F", "C1", "MYSURU", "TALUK", "C1,C1", 202)));
        Assert.Equal("C1,D1", file.Rows.Single().SpecialClaim);
        Assert.Equal(["C", "D"], new KeaStudent { SpecialClaim = file.Rows.Single().SpecialClaim }.SpecialGroups);
        Assert.Single(file.Errors);
        Assert.Equal("D2", Claims.For("C1,D2", "D"));
    }

    // ---- Special register ----

    [Fact]
    public async Task Special_register_is_checked_and_saved()
    {
        using var t = new TestDb();
        await t.SeedAsync();
        await ImportKeaAsync(t, new K("K1", 1, "ANU", "F", "SC-B", "MYSURU", "TALUK", null, 202));
        var bad = SpecialImport.Parse(SpecialSheet(
            new S("S1", "yesterday", "X", "F", "C1", "E1", "MYSURU", "TALUK", "Y", null, 202),
            new S("S2", "01-06-2027 10:00", "Y", "F", "C1", "", "MYSURU", "TALUK", "maybe", null, 202),
            new S("S3", "01-06-2027 10:00", "Z", "F", "C1", "E1", "MYSURU", "TALUK", "Y", "K1", 101)));
        await SpecialImport.CheckAgainstDbAsync(t.Db, bad, TestDb.Year);
        var text = string.Join("\n", bad.Errors);
        Assert.Contains("received on 'yesterday'", text);
        Assert.Contains("special category is missing", text);
        Assert.Contains("documents verified 'maybe'", text);
        Assert.Contains("outside", text);

        await ImportSpecialAsync(t, new S("S1", "01-06-2027 10:00", "BHAVANA", "F", "SC-B", "E1, B1", "MYSURU", "TALUK", "YES", null, 202));
        var s = await t.Db.SpecialApplications.SingleAsync();
        Assert.Equal(("E1,B1", true, new DateTime(2027, 6, 1, 10, 0, 0)), (s.Claims, s.DocumentsVerified, s.ReceivedAt));
    }

    [Fact]
    public async Task Special_seat_goes_to_an_exam_taker_first_even_if_another_child_applied_earlier()
    {
        using var t = new TestDb();
        await t.SeedAsync();
        await ImportKeaAsync(t, new K("K1", 5, "ANU", "F", "SC-B", "MYSURU", "TALUK", null, 202));
        await ImportSpecialAsync(t,
            new S("S1", "01-06-2027 09:00", "BHAVANA", "F", "SC-B", "E1", "MYSURU", "TALUK", "Y", null, 202),
            new S("S2", "02-06-2027 09:00", "ANU", "F", "SC-B", "E1", "MYSURU", "TALUK", "Y", "K1", 202));
        var p = await RoundAsync(t);
        Assert.Equal(["K1"], p.Allotted.Select(a => a.ApplicationNo));
        var a = await t.Db.Allotments.Include(x => x.Seat).SingleAsync();
        Assert.Equal(("SCBFEL", "E1"), (a.Seat!.Code.ToString(), a.SubGroup));
        Assert.NotNull(a.KeaStudentId);
        Assert.NotNull(a.SpecialApplicationId);
    }

    [Fact]
    public async Task Register_only_children_go_by_time_received_and_never_get_a_regular_seat()
    {
        using var t = new TestDb();
        await t.SeedAsync();
        await ImportSpecialAsync(t,
            new S("S2", "02-06-2027 09:00", "CHARU", "F", "SC-B", "E1", "MYSURU", "TALUK", "Y", null, 202),
            new S("S1", "01-06-2027 09:00", "BHAVANA", "F", "SC-B", "E1", "MYSURU", "TALUK", "Y", null, 202),
            new S("S3", "01-06-2027 08:00", "DIVYA", "F", "SC-B", "E1", "MYSURU", "TALUK", "N", null, 202),
            new S("S4", "01-06-2027 08:00", "ESHA", "F", "C1", "D1", "MYSURU", "TALUK", "Y", null, 202));
        var p = await RoundAsync(t);
        // DIVYA's documents are not verified; ESHA's D seat (3BFDN) is for 3B, and she may not take the free C1 regular seats.
        var a = await t.Db.Allotments.Include(x => x.Seat).SingleAsync();
        Assert.Equal(("BHAVANA", "SP-S1/1", "SCBFEL"), (a.StudentName, a.AllotmentNo, a.Seat!.Code.ToString()));
        Assert.Null(a.KeaStudentId);
        Assert.Equal(UnallottedReason.AllTaken, (await t.Db.SpecialApplications.SingleAsync(s => s.ApplicationNo == "S2")).LastReason);
        Assert.DoesNotContain(p.Allotted, x => x.Name == "ESHA" || x.Name == "DIVYA");
    }

    // ---- GO 12-11-2021 para 10 ----

    [Fact]
    public void Conversion_order_is_the_GOs_and_mistakes_are_caught()
    {
        var errors = new List<string>();
        var order = ConversionOrder.Parse(ConversionOrder.Default, errors);
        Assert.Empty(errors);
        Assert.Equal(["C1", "2B", "3A", "3B", "SC", "ST"], order["2A"]);
        ConversionOrder.Parse("SC: ST, SC, XX\nST: SC", errors);
        Assert.Contains(errors, e => e.Contains("cannot pass to itself"));
        Assert.Contains(errors, e => e.Contains("'XX'"));
        Assert.Contains(errors, e => e.Contains("the order for C1 is missing"));
    }

    [Fact]
    public void Chain_tries_the_other_gender_first_then_the_next_category()
    {
        var order = ConversionOrder.Parse(ConversionOrder.Default, []);
        var chain = GoConversion.Chain("2A", null, 'M', "CO-EDU", order).Take(3).ToList();
        Assert.Equal([("2A", (string?)null, 'F'), ("C1", null, 'M'), ("C1", null, 'F')], chain);
        Assert.All(GoConversion.Chain("C1", null, 'F', "GIRLS", order), c => Assert.Equal('F', c.Gender));
    }

    [Fact]
    public async Task Empty_boys_seat_passes_to_a_waiting_girl_of_the_same_category()
    {
        using var t = new TestDb();
        await t.SeedAsync();
        await ImportKeaAsync(t, new K("G1", 1, "GOWRI", "F", "2A", "BAGALKOTE", "TALUK", null, 101));
        await Assert.ThrowsAsync<AdmissionRuleException>(() => Go(t).PreviewAsync(TestDb.Year, null, TestDb.HeadOffice)); // no round yet
        await RoundAsync(t); // nobody placed: no 2A girls' seat
        await t.Db.Rounds.AddAsync(new Round { Year = TestDb.Year, Number = 1, Name = "State round 1", Kind = RoundKind.State, OpensOn = t.Today, ClosesOn = t.Today });
        await t.Db.SaveChangesAsync();

        var p = await Go(t).PreviewAsync(TestDb.Year, null, TestDb.HeadOffice);
        var line = Assert.Single(p.Lines);
        Assert.Equal(("2AM_REG_L", "2AF_REG_L", 1), (line.From.ToString(), line.To.ToString(), line.Waiting));

        Assert.Equal(1, await Go(t).ConfirmAsync(TestDb.Year, null, p.Fingerprint, TestDb.HeadOffice));
        var seat = await t.Db.Seats.SingleAsync(s => s.Id == line.SeatId);
        Assert.Equal(("2AF_REG_L", "2AM_REG_L"), (seat.Code.ToString(), seat.OriginalCode!.ToString()));
        Assert.True(await t.Db.Audit.AnyAsync(a => a.Action == "SeatConvertedByGo"));

        var next = await Runner(t).PreviewAsync(State, TestDb.HeadOffice);
        Assert.Equal(["G1"], next.Allotted.Select(a => a.ApplicationNo));
    }

    [Fact]
    public async Task A_waiting_special_claimant_with_a_kea_rank_counts_for_regular_seats_too()
    {
        // KREIS decision 21-12-2026: a special claimant with KEA marks tries regular seats first,
        // so an empty regular seat may pass to their kind (found in the full district demo).
        using var t = new TestDb();
        await t.SeedAsync();
        // Claims group D: school 101 has no group D seat, so she stays waiting.
        await ImportKeaAsync(t, new K("G1", 1, "GOWRI", "F", "2A", "BAGALKOTE", "TALUK", "D1", 101));
        await RoundAsync(t);
        await t.Db.Rounds.AddAsync(new Round { Year = TestDb.Year, Number = 1, Name = "State round 1", Kind = RoundKind.State, OpensOn = t.Today, ClosesOn = t.Today });
        await t.Db.SaveChangesAsync();

        var p = await Go(t).PreviewAsync(TestDb.Year, null, TestDb.HeadOffice);
        Assert.Contains(p.Lines, l => (l.From.ToString(), l.To.ToString()) == ("2AM_REG_L", "2AF_REG_L"));
    }

    [Fact]
    public async Task Seat_stays_when_its_own_kind_is_waiting_and_otherwise_follows_the_category_order()
    {
        using var t = new TestDb();
        await t.SeedAsync();
        // Two 2A boys and one C1 boy want school 101, which has one 2A boys' seat.
        await ImportKeaAsync(t,
            new K("B1", 1, "ARJUN", "M", "2A", "BAGALKOTE", "TALUK", null, 101),
            new K("B2", 2, "BHARAT", "M", "2A", "BAGALKOTE", "TALUK", null, 101),
            new K("C1", 3, "CHETAN", "M", "C1", "BAGALKOTE", "TALUK", null, 101));
        await RoundAsync(t);
        await t.Service.MarkNotReportedAsync((await t.Db.Allotments.SingleAsync()).Id, "Parent not reached by phone", TestDb.School(101));
        // BHARAT (2A boy) still waits, so the freed seat stays 2A boys'.
        Assert.DoesNotContain((await Go(t).PreviewAsync(TestDb.Year, null, TestDb.HeadOffice)).Lines, l => l.From.ToString() == "2AM_REG_L");

        await RoundAsync(t); // BHARAT takes it
        await t.Service.MarkNotReportedAsync((await t.Db.Allotments.SingleAsync(a => a.StudentName == "BHARAT")).Id, "Parent not reached by phone", TestDb.School(101));
        var p = await Go(t).PreviewAsync(TestDb.Year, null, TestDb.HeadOffice);
        // No 2A girl waits; C1 is next for 2A. CHETAN is the only one waiting, so the empty SC girls' seat stays.
        Assert.Equal(("2AM_REG_L", "C1M_REG_L"), (Assert.Single(p.Lines).From.ToString(), p.Lines[0].To.ToString()));
    }

    [Fact]
    public async Task An_empty_GM_seat_stays_while_any_child_of_its_gender_waits_for_the_school()
    {
        // KREIS, 22-12-2026: GM seats are open to every child by merit, so a waiting 2A boy keeps a GM boys' seat as it is.
        using var t = new TestDb();
        await t.SeedAsync();
        await ImportKeaAsync(t,
            new K("B1", 1, "ARJUN", "M", "2A", "BAGALKOTE", "TALUK", null, 101),
            new K("B2", 2, "BHARAT", "M", "2A", "BAGALKOTE", "TALUK", null, 101),
            new K("G1", 3, "GEETHA", "F", "GM", "BAGALKOTE", "TALUK", null, 101));
        await RoundAsync(t); // ARJUN takes the only 2A boys' seat; BHARAT and GEETHA wait
        t.Db.Seats.Add(new Seat { Year = TestDb.Year, SchoolCode = 101, MatrixNo = 99, Category = "GM", Gender = 'M', Group = SeatCode.Regular, Locality = 'L' });
        await t.Db.SaveChangesAsync();

        var p = await Go(t).PreviewAsync(TestDb.Year, null, TestDb.HeadOffice);
        Assert.DoesNotContain(p.Lines, l => l.From.Category == "GM");
    }

    [Fact]
    public async Task District_officer_converts_only_in_own_district_after_hand_over()
    {
        using var t = new TestDb();
        await t.SeedAsync();
        await ImportKeaAsync(t, new K("G1", 1, "GOWRI", "F", "2A", "BAGALKOTE", "TALUK", null, 101));
        await t.Db.Rounds.AddAsync(new Round { Year = TestDb.Year, Number = 1, Name = "State round 1", Kind = RoundKind.State, OpensOn = t.Today, ClosesOn = t.Today });
        await t.Db.SaveChangesAsync();
        var bagalkote = TestDb.District("BAGALKOTE");
        await Assert.ThrowsAsync<AdmissionRuleException>(() => Go(t).PreviewAsync(TestDb.Year, "BAGALKOTE", bagalkote));
        await Runner(t).HandOverAsync(TestDb.Year, TestDb.HeadOffice);
        await Assert.ThrowsAsync<AdmissionRuleException>(() => Go(t).PreviewAsync(TestDb.Year, "MYSURU", bagalkote));
        await Assert.ThrowsAsync<AdmissionRuleException>(() => Go(t).PreviewAsync(TestDb.Year, null, bagalkote));
        await Assert.ThrowsAsync<AdmissionRuleException>(() => Go(t).SaveOrderAsync(ConversionOrder.Default, bagalkote));
        Assert.Single((await Go(t).PreviewAsync(TestDb.Year, "BAGALKOTE", bagalkote)).Lines);
        Assert.Empty((await Go(t).PreviewAsync(TestDb.Year, "MYSURU", TestDb.HeadOffice)).Lines);
    }

    // ---- Staff children ----

    [Fact]
    public async Task Staff_child_gets_an_extra_seat_outside_rounds_and_totals()
    {
        using var t = new TestDb();
        await t.SeedAsync();
        var extra = new ExtraSeats(t.Db, t.Clock);
        var child = new StaffChild(101, "MANOJ", 'M', "2A", "Son of the school's cook, order HO/123", t.Today.AddDays(5));
        await Assert.ThrowsAsync<AdmissionRuleException>(() => extra.AddStaffChildAsync(TestDb.Year, child, TestDb.District("BAGALKOTE")));
        await Assert.ThrowsAsync<AdmissionRuleException>(() => extra.AddStaffChildAsync(TestDb.Year, child with { Reason = "short" }, TestDb.HeadOffice));
        await Assert.ThrowsAsync<AdmissionRuleException>(() => extra.AddStaffChildAsync(TestDb.Year, child with { School = 202 }, TestDb.HeadOffice)); // girls' school

        var a = await extra.AddStaffChildAsync(TestDb.Year, child, TestDb.HeadOffice);
        var seat = await t.Db.Seats.SingleAsync(s => s.Id == a.SeatId);
        Assert.True(seat.IsExtra);
        Assert.Equal(AllotmentStatus.Allotted, a.Status);
        Assert.Single(await TestDb.School(101).Allotments(t.Db.Allotments).ToListAsync());
        Assert.Single(await extra.ListAsync(TestDb.Year, TestDb.HeadOffice));

        // A merit round leaves the extra seat alone and uses the school's own 2A boys' seat.
        await ImportKeaAsync(t, new K("B1", 1, "ARJUN", "M", "2A", "BAGALKOTE", "TALUK", null, 101));
        await RoundAsync(t);
        var arjun = await t.Db.Allotments.Include(x => x.Seat).SingleAsync(x => x.StudentName == "ARJUN");
        Assert.False(arjun.Seat!.IsExtra);

        // The school admits the child like any other student.
        await t.AdmitAsync(a.Id, t.GoodAdmission(), TestDb.School(101));
        Assert.Equal(AllotmentStatus.Admitted, (await t.Db.Allotments.FindAsync(a.Id))!.Status);
    }

    // ---- GO 27-04-2026: special seats only for special children, widened to other groups, then the division ----

    [Fact]
    public async Task Division_round_places_unplaced_special_children_in_nearby_districts_own_group_first()
    {
        using var t = new TestDb();
        // Mysuru division: 202 Mysuru; Mandya is Mysuru's nearest neighbour, Hassan comes later. 505 Bagalkote is another division.
        var file = SeatMatrixImport.Parse(
            TestDb.SeatSheet([(1, "SCBFEL", 202, "GIRLS"), (1, "SCBFAL", 303, "GIRLS"), (1, "SCBFCN", 404, "GIRLS"), (1, "SCBFCN", 505, "GIRLS")]),
            TestDb.AbstractSheet([(202, "MYSURU", "HUNSUR", 1), (303, "MANDYA", "MADDUR", 1), (404, "HASSAN", "ARKALGUD", 1), (505, "BAGALKOTE", "MUDHOL", 1)]),
            TestDb.Year);
        Assert.Empty(file.Errors);
        await SeatMatrixImport.SaveAsync(t.Db, file, TestDb.Year, "ho");
        await ImportSpecialAsync(t,
            new S("S1", "01-06-2027 09:00", "BHAVANA", "F", "SC-B", "E1", "MYSURU", "TALUK", "Y", null, 202),
            new S("S2", "02-06-2027 09:00", "CHARU", "F", "SC-B", "C1", "MYSURU", "TALUK", "Y", null, 202),
            new S("S3", "03-06-2027 09:00", "DIVYA", "F", "SC-B", "C2", "MYSURU", "TALUK", "Y", null, 202));
        Assert.Equal(["S1"], (await RoundAsync(t)).Allotted.Select(a => a.ApplicationNo));

        var division = new RunRequest(TestDb.Year, RoundKind.Division, "Mysuru");
        await Assert.ThrowsAsync<AdmissionRuleException>(() => Runner(t).PreviewAsync(division, TestDb.HeadOffice)); // not handed over yet
        await Runner(t).HandOverAsync(TestDb.Year, TestDb.HeadOffice);
        await Assert.ThrowsAsync<AdmissionRuleException>(() => Runner(t).PreviewAsync(division, TestDb.District("MYSURU")));

        var p = await Runner(t).PreviewAsync(division, TestDb.HeadOffice);
        Assert.Equal(2, p.Students); // BHAVANA holds a seat, so she is not in it
        // CHARU (earlier) takes the C seat in Hassan, her own group, before the A seat in nearer Mandya; DIVYA gets the A seat.
        Assert.Equal(["CHARU 404 0", "DIVYA 303 0"], p.Allotted.OrderBy(a => a.Name).Select(a => $"{a.Name} {a.School} {a.OptionNo}"));
        var (round, _) = await Runner(t).ConfirmAsync(division, p.Fingerprint, null, t.Today, t.Today.AddDays(7), TestDb.HeadOffice);
        Assert.Equal(("Mysuru division round 1 (special seats)", "Mysuru"), (round.Name, round.District));
        var charu = await t.Db.Allotments.Include(a => a.Seat).SingleAsync(a => a.StudentName == "CHARU");
        Assert.Equal((404, (int?)null, "C1"), (charu.Seat!.SchoolCode, charu.OptionNo, charu.SubGroup));
        Assert.Single(await TestDb.School(303).Allotments(t.Db.Allotments).ToListAsync()); // shows in the Mandya school's login
        Assert.Empty(await TestDb.School(505).Allotments(t.Db.Allotments).ToListAsync());
    }

    [Fact]
    public async Task Division_round_gives_only_special_seats_even_to_a_child_with_a_kea_rank()
    {
        // Found in the Belagavi demo: an unplaced special claimant with a KEA rank was given an empty regular seat in
        // the nearest district. The division round is for special seats only.
        using var t = new TestDb();
        var file = SeatMatrixImport.Parse(
            TestDb.SeatSheet([(1, "STF_REG_L", 202, "GIRLS"), (1, "SCBF_REG_L", 303, "GIRLS"), (1, "SCBFCN", 404, "GIRLS")]),
            TestDb.AbstractSheet([(202, "MYSURU", "HUNSUR", 1), (303, "MANDYA", "MADDUR", 1), (404, "HASSAN", "ARKALGUD", 1)]),
            TestDb.Year);
        await SeatMatrixImport.SaveAsync(t.Db, file, TestDb.Year, "ho");
        await ImportKeaAsync(t, new K("K1", 1, "ANUSHA", "F", "SC-B", "MYSURU", "HUNSUR", "C1", 202));
        await Runner(t).HandOverAsync(TestDb.Year, TestDb.HeadOffice);
        var p = await Runner(t).PreviewAsync(new RunRequest(TestDb.Year, RoundKind.Division, "Mysuru"), TestDb.HeadOffice);
        Assert.Equal(("ANUSHA", 404, "SCBFCN"), (p.Allotted.Single().Name, p.Allotted.Single().School, p.Allotted.Single().SeatCode));
    }

    [Fact]
    public async Task District_round_gives_a_special_seat_to_another_group_when_its_own_group_has_no_child()
    {
        using var t = new TestDb();
        await t.SeedAsync();
        await ImportSpecialAsync(t, new S("S1", "01-06-2027 09:00", "BHAVANA", "F", "SC-B", "C1", "MYSURU", "TALUK", "Y", null, 202));
        // State round: the E seat (SCBFEL) is only for group E.
        Assert.Empty((await Runner(t).PreviewAsync(State, TestDb.HeadOffice)).Allotted);
        await Runner(t).HandOverAsync(TestDb.Year, TestDb.HeadOffice);
        var req = new RunRequest(TestDb.Year, RoundKind.District, "MYSURU");
        var p = await Runner(t).PreviewAsync(req, TestDb.District("MYSURU"));
        Assert.Equal(("BHAVANA", "SCBFEL", 1), (p.Allotted.Single().Name, p.Allotted.Single().SeatCode, p.Allotted.Single().OptionNo));
    }
}
