using KreisAdmission.Core.Allotting;
using KreisAdmission.Core.Domain;
using KreisAdmission.Core.Import;
using KreisAdmission.Core.Services;
using Microsoft.EntityFrameworkCore;

namespace KreisAdmission.Tests;

/// <summary>KEA list import and allotment rounds on the database, as head office and district officers use them.</summary>
public class AllotmentRunnerTests
{
    public sealed record K(string No, int Rank, string Name, string Gender, string Category, string District, string Taluk, string? Special, params int[] Options);

    public static Sheet KeaSheet(params K[] rows) => new()
    {
        Name = "kea",
        Headers = ["APPLICATION NO", "RANK", "MARKS", "STUDENT NAME", "GENDER", "CATEGORY", "SPECIAL CATEGORY", "DISTRICT", "TALUK", "PARENT MOBILE", "OPTION 1", "OPTION 2", "OPTION 3"],
        Rows = rows.Select((r, i) => new SheetRow(i + 2,
        [
            r.No, r.Rank.ToString(), "80.5", r.Name, r.Gender, r.Category, r.Special ?? "", r.District, r.Taluk, "9845012345",
            r.Options.Length > 0 ? r.Options[0].ToString() : "", r.Options.Length > 1 ? r.Options[1].ToString() : "", r.Options.Length > 2 ? r.Options[2].ToString() : "",
        ])).ToList(),
    };

    private static async Task ImportKeaAsync(TestDb t, params K[] rows)
    {
        var file = KeaImport.Parse(KeaSheet(rows));
        await KeaImport.CheckAgainstDbAsync(t.Db, file, TestDb.Year);
        Assert.Empty(file.Errors);
        await KeaImport.SaveAsync(t.Db, file, TestDb.Year, "ho", "kea.csv", t.Clock.Now.UtcDateTime);
    }

    private static AllotmentRunner Runner(TestDb t) => new(t.Db, t.Clock);
    private static readonly RunRequest State = new(TestDb.Year, RoundKind.State);

    /// <summary>Adds school 303 in Mysuru (same taluk as 202) with one C1 girls' local seat.</summary>
    private static async Task AddSchool303Async(TestDb t)
    {
        t.Db.Schools.Add(new School { Code = 303, Name = "SCHOOL 303", District = "MYSURU", Division = "Mysuru", Taluk = "TALUK" });
        t.Db.Seats.Add(new Seat { Year = TestDb.Year, SchoolCode = 303, MatrixNo = 1, Category = "C1", Gender = 'F', Group = SeatCode.Regular, OriginalGroup = SeatCode.Regular, Locality = 'L' });
        await t.Db.SaveChangesAsync();
    }

    private static async Task<Round> ConfirmAsync(TestDb t, RunRequest req, AreaScope who)
    {
        var p = await Runner(t).PreviewAsync(req, who);
        var (round, _) = await Runner(t).ConfirmAsync(req, p.Fingerprint, null, t.Today, t.Today.AddDays(7), who);
        return round;
    }

    [Fact]
    public void Kea_file_is_checked_row_by_row()
    {
        var file = KeaImport.Parse(KeaSheet(
            new K("A1", 1, "ANU", "F", "C1", "MYSURU", "TALUK", null, 202),
            new K("A2", 1, "BINDU", "F", "SC", "MYSURU", "TALUK", null, 202),
            new K("A3", 3, "CHAITRA", "X", "SC-B", "MYSORE CITY", "TALUK", "Z9", 202, 202),
            new K("A1", 4, "DEEPA", "F", "GM", "MYSURU", "", null)));
        var text = string.Join("\n", file.Errors);
        Assert.Contains("category 'SC'", text);
        Assert.Contains("gender 'X'", text);
        Assert.Contains("not a Karnataka district", text);
        Assert.Contains("special category 'Z9'", text);
        Assert.Contains("listed 2 times", text);
        Assert.Contains("taluk is missing", text);
        Assert.Contains("no school options", text);
        Assert.Contains("application number A1 appears 2 times", text);
        Assert.Contains("rank 1 appears 2 times", text);
    }

    [Fact]
    public async Task Kea_options_must_be_schools_with_seats_and_reimport_updates()
    {
        using var t = new TestDb();
        await t.SeedAsync();
        var file = KeaImport.Parse(KeaSheet(new K("A1", 1, "ANU", "F", "C1", "MYSURU", "TALUK", null, 202, 999)));
        await KeaImport.CheckAgainstDbAsync(t.Db, file, TestDb.Year);
        Assert.Contains(file.Errors, e => e.Message.Contains("999"));

        await ImportKeaAsync(t, new K("A1", 1, "ANU", "F", "C1", "MYSURU", "TALUK", null, 202), new K("A2", 2, "BINDU", "F", "C1", "MYSURU", "TALUK", null, 202));
        // KEA corrects the ranks: the two students swap.
        await ImportKeaAsync(t, new K("A1", 2, "ANU", "F", "C1", "MYSURU", "TALUK", null, 202), new K("A2", 1, "BINDU", "F", "C1", "MYSURU", "TALUK", null, 202));
        Assert.Equal(1, (await t.Db.KeaStudents.SingleAsync(k => k.ApplicationNo == "A2")).Rank);
    }

    [Fact]
    public async Task Confirmed_round_puts_students_in_the_schools_login_with_rank_and_option()
    {
        using var t = new TestDb();
        await t.SeedAsync();
        await ImportKeaAsync(t,
            new K("B1", 1, "ARJUN", "M", "2A", "BAGALKOTE", "TALUK", null, 101),
            new K("B2", 2, "BHARAT", "M", "2A", "BAGALKOTE", "TALUK", null, 101),
            new K("G1", 3, "CHAITRA", "F", "C1", "MYSURU", "TALUK", null, 202),
            new K("G2", 4, "DEEPA", "F", "C1", "MYSURU", "HUNSUR", null, 202));

        var p = await Runner(t).PreviewAsync(State, TestDb.HeadOffice);
        Assert.Equal(["B1", "G1"], p.Allotted.Select(a => a.ApplicationNo));
        Assert.Equal(UnallottedReason.AllTaken, p.Unallotted.Single(u => u.ApplicationNo == "B2").Reason);
        Assert.Equal(UnallottedReason.NoMatchingSeat, p.Unallotted.Single(u => u.ApplicationNo == "G2").Reason); // local seats only, she lives in another taluk
        Assert.Equal(0, await t.Db.Allotments.CountAsync()); // a preview saves nothing

        var (round, _) = await Runner(t).ConfirmAsync(State, p.Fingerprint, null, t.Today, t.Today.AddDays(7), TestDb.HeadOffice);
        Assert.Equal("State round 1", round.Name);
        var seen = await TestDb.School(101).Allotments(t.Db.Allotments).Include(a => a.Seat).SingleAsync();
        Assert.Equal(("ARJUN", 1, 1, 1, "2AM_REG_L", AllotmentStatus.Allotted), (seen.StudentName, seen.Rank, seen.OptionNo, seen.OptionCount, seen.Seat!.Code.ToString(), seen.Status));
        Assert.Equal("9845012345", seen.ParentMobile);
        Assert.Equal(UnallottedReason.AllTaken, (await t.Db.KeaStudents.SingleAsync(k => k.ApplicationNo == "B2")).LastReason);

        // The next round has nobody new to place: the waiting students hold their seats.
        var again = await Runner(t).PreviewAsync(State, TestDb.HeadOffice);
        Assert.Empty(again.Allotted);
    }

    [Fact]
    public async Task Preview_made_before_a_change_cannot_be_confirmed()
    {
        using var t = new TestDb();
        await t.SeedAsync();
        await ImportKeaAsync(t, new K("G1", 1, "CHAITRA", "F", "C1", "MYSURU", "TALUK", null, 202));
        await ConfirmAsync(t, State, TestDb.HeadOffice);
        await ImportKeaAsync(t, new K("G1", 1, "CHAITRA", "F", "C1", "MYSURU", "TALUK", null, 202), new K("G2", 2, "DEEPA", "F", "C1", "MYSURU", "TALUK", null, 202));
        var p = await Runner(t).PreviewAsync(State, TestDb.HeadOffice);

        var g1 = await t.Db.Allotments.SingleAsync();
        await t.Service.MarkNotReportedAsync(g1.Id, "Parent not reached by phone", TestDb.School(202));

        var ex = await Assert.ThrowsAsync<AdmissionRuleException>(() =>
            Runner(t).ConfirmAsync(State, p.Fingerprint, null, t.Today, t.Today.AddDays(7), TestDb.HeadOffice));
        Assert.Contains("fresh preview", ex.Message);
    }

    [Fact]
    public async Task Student_who_did_not_report_is_out_of_state_rounds_but_a_district_can_bring_them_back()
    {
        using var t = new TestDb();
        await t.SeedAsync();
        await ImportKeaAsync(t, new K("G1", 1, "CHAITRA", "F", "C1", "MYSURU", "TALUK", null, 202));
        await ConfirmAsync(t, State, TestDb.HeadOffice);
        await t.Service.MarkNotReportedAsync((await t.Db.Allotments.SingleAsync()).Id, "Parent not reached by phone", TestDb.School(202));

        Assert.Equal(0, (await Runner(t).PreviewAsync(State, TestDb.HeadOffice)).Students);
        await Runner(t).HandOverAsync(TestDb.Year, TestDb.HeadOffice);
        var mysuru = TestDb.District("MYSURU");
        Assert.Equal(0, (await Runner(t).PreviewAsync(new(TestDb.Year, RoundKind.District, "MYSURU"), mysuru)).Students);
        Assert.Single((await Runner(t).PreviewAsync(new(TestDb.Year, RoundKind.District, "MYSURU", IncludeNotReported: true), mysuru)).Allotted);
    }

    [Fact]
    public async Task District_rounds_come_after_hand_over_and_stay_inside_the_district()
    {
        using var t = new TestDb();
        await t.SeedAsync();
        await ImportKeaAsync(t,
            new K("G1", 1, "CHAITRA", "F", "C1", "MYSURU", "TALUK", null, 202),
            new K("B1", 2, "ARJUN", "M", "2A", "BAGALKOTE", "TALUK", null, 101),
            // A Bagalkote resident is not in Mysuru's round.
            new K("G3", 3, "ESHA", "F", "C1", "BAGALKOTE", "TALUK", null, 101));
        var mysuruRound = new RunRequest(TestDb.Year, RoundKind.District, "MYSURU");
        var mysuru = TestDb.District("MYSURU");

        await Assert.ThrowsAsync<AdmissionRuleException>(() => Runner(t).PreviewAsync(mysuruRound, mysuru));
        await Runner(t).HandOverAsync(TestDb.Year, TestDb.HeadOffice);
        await Assert.ThrowsAsync<AdmissionRuleException>(() => Runner(t).PreviewAsync(State, TestDb.HeadOffice));
        await Assert.ThrowsAsync<AdmissionRuleException>(() => Runner(t).PreviewAsync(mysuruRound, TestDb.District("BAGALKOTE")));
        await Assert.ThrowsAsync<AdmissionRuleException>(() => Runner(t).PreviewAsync(State, mysuru));

        var p = await Runner(t).PreviewAsync(mysuruRound, mysuru);
        Assert.Equal(["G1"], p.Allotted.Select(a => a.ApplicationNo));
        Assert.Equal(1, p.Students);
        var round = await ConfirmAsync(t, mysuruRound, mysuru);
        Assert.Equal((RoundKind.District, "MYSURU", "Mysuru district round 1"), (round.Kind, round.District, round.Name));
        Assert.Single(await t.Db.Allotments.ToListAsync());
    }

    [Fact]
    public async Task Upgrade_moves_an_admitted_student_to_a_higher_option_and_both_schools_see_it()
    {
        using var t = new TestDb();
        await t.SeedAsync();
        await AddSchool303Async(t);
        await ImportKeaAsync(t,
            new K("G1", 1, "ANU", "F", "C1", "MYSURU", "TALUK", null, 202),
            new K("G2", 2, "BINDU", "F", "C1", "MYSURU", "TALUK", null, 202),
            new K("G3", 3, "CHAITRA", "F", "C1", "MYSURU", "TALUK", null, 202, 303));
        await ConfirmAsync(t, State, TestDb.HeadOffice);
        var g3 = await t.Db.Allotments.Include(a => a.Seat).SingleAsync(a => a.StudentName == "CHAITRA");
        Assert.Equal((303, 2), (g3.Seat!.SchoolCode, g3.OptionNo));

        await t.AdmitAsync(g3.Id, t.GoodAdmission() with { WantsUpgrade = true }, TestDb.HeadOffice);
        Assert.True((await t.Db.Allotments.FindAsync(g3.Id))!.WantsUpgrade);
        // ANU does not report, so a seat at 202 is free in round 2.
        await t.Service.MarkNotReportedAsync((await t.Db.Allotments.SingleAsync(a => a.StudentName == "ANU")).Id, "Parent not reached by phone", TestDb.School(202));

        var p = await Runner(t).PreviewAsync(State, TestDb.HeadOffice);
        var move = p.Allotted.Single();
        Assert.Equal(("G3", 202, 1, (int?)303), (move.ApplicationNo, move.School, move.OptionNo, move.MovedFromSchool));
        await Runner(t).ConfirmAsync(State, p.Fingerprint, null, t.Today, t.Today.AddDays(7), TestDb.HeadOffice);

        await t.Db.Entry(g3).ReloadAsync();
        Assert.Equal(AllotmentStatus.Upgraded, g3.Status);
        Assert.Contains("school 202", g3.Reason);
        var now = await TestDb.School(202).Allotments(t.Db.Allotments).SingleAsync(a => a.StudentName == "CHAITRA");
        Assert.Equal((AllotmentStatus.Allotted, 1), (now.Status, now.OptionNo));
        // The old record cannot be changed any more, and the old seat is free again.
        await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.MarkNotReportedAsync(g3.Id, null, TestDb.HeadOffice));
        Assert.False(await t.Db.Allotments.AnyAsync(a => a.SeatId == g3.SeatId && (a.Status == AllotmentStatus.Allotted || a.Status == AllotmentStatus.Admitted)));
    }

    [Fact]
    public async Task First_option_students_cannot_ask_for_an_upgrade()
    {
        using var t = new TestDb();
        await t.SeedAsync();
        await ImportKeaAsync(t, new K("G1", 1, "ANU", "F", "C1", "MYSURU", "TALUK", null, 202));
        await ConfirmAsync(t, State, TestDb.HeadOffice);
        var a = await t.Db.Allotments.SingleAsync();
        await t.AdmitAsync(a.Id, t.GoodAdmission() with { WantsUpgrade = true }, TestDb.HeadOffice);
        Assert.False((await t.Db.Allotments.FindAsync(a.Id))!.WantsUpgrade);
    }

    [Fact]
    public async Task Allotment_by_school_counts_each_round_and_keeps_to_the_users_area()
    {
        using var t = new TestDb();
        await t.SeedAsync();
        await ImportKeaAsync(t, new K("A1", 1, "ANU", "F", "C1", "MYSURU", "TALUK", null, 202), new K("A2", 2, "BINDU", "F", "C1", "MYSURU", "TALUK", null, 202),
            new K("B1", 1, "ARJUN", "M", "2A", "BAGALKOTE", "TALUK", null, 101));
        var round = await ConfirmAsync(t, State, TestDb.HeadOffice);
        var report = new AllotmentBySchool(t.Db);

        var (rounds, lines) = await report.SummaryAsync(TestDb.Year, TestDb.HeadOffice);
        Assert.Equal([round.Id], rounds.Select(r => r.Id));
        var mysuru = lines.Single(l => l.Code == 202);
        Assert.Equal((4, 2, 2, 0, 2, (decimal?)80.5m), (mysuru.Seats, mysuru.ByRound[round.Id], mysuru.Held, mysuru.EmptyRegular, mysuru.EmptySpecial, mysuru.LowestRegularMarks));
        Assert.Equal([202], (await report.SummaryAsync(TestDb.Year, TestDb.District("MYSURU"))).Lines.Select(l => l.Code));

        Assert.Null(await report.DetailAsync(TestDb.Year, TestDb.School(101), 202)); // another school's page is not shown
        var detail = (await report.DetailAsync(TestDb.Year, TestDb.School(202), 202))!;
        Assert.Equal(["ANU", "BINDU"], detail.Children.Select(c => c.Name));
        Assert.Equal(("A1", 1, 1), (detail.Children[0].ApplicationNo, detail.Children[0].Rank, detail.Children[0].OptionNo));
        var c1 = detail.Seats.Single(x => x.Code.ToString() == "C1F_REG_L");
        Assert.Equal((2, 2, 0), (c1.Seats, c1.Held, c1.Empty));
        Assert.Equal(2, detail.Seats.Where(x => x.Code.Group != SeatCode.Regular).Sum(x => x.Empty));
    }
}
