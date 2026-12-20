using KreisAdmission.Core.Domain;
using KreisAdmission.Core.Import;
using KreisAdmission.Core.Services;
using Microsoft.EntityFrameworkCore;

namespace KreisAdmission.Tests;

public class AllotmentImportTests
{
    [Fact]
    public void Reports_row_errors_in_the_file()
    {
        var file = AllotmentImport.Parse(TestDb.AllotmentSheet(
            ("1", "RAVI", "M", 101, "2AM_REG_L", null),
            ("1", "RAVI AGAIN", "M", 101, "2AM_REG_L", null),
            ("2", "SITA", "F", 101, "2AM_REG_L", null),   // girl on a boys' seat
            ("3", "", "X", 101, "NOPE", null),
            ("4", "MANJU", "M", 101, "STMAL", "C2")));    // sub-category from group C on an A seat
        Assert.Contains(file.Errors, e => e.Message.Contains("allotment number 1 appears 2 times"));
        Assert.Contains(file.Errors, e => e.Row == 4 && e.Message.Contains("girl is allotted to a boys' seat"));
        Assert.Contains(file.Errors, e => e.Row == 5 && e.Message.Contains("student name is missing") && e.Message.Contains("gender 'X'") && e.Message.Contains("'NOPE'"));
        Assert.Contains(file.Errors, e => e.Row == 6 && e.Message.Contains("C2 does not belong to seat group A"));
    }

    [Fact]
    public async Task Checks_schools_vacant_seats_and_reused_numbers_against_the_database()
    {
        using var t = new TestDb();
        await t.SeedAsync();
        await t.ImportRoundAsync(("R1-1", "ANITHA", "F", 202, "C1F_REG_L", null));

        var file = AllotmentImport.Parse(TestDb.AllotmentSheet(
            ("R1-1", "ANITHA", "F", 202, "C1F_REG_L", null),     // number used in round 1
            ("R2-1", "BHAVYA", "F", 202, "C1F_REG_L", null),     // one C1F_REG_L seat left: fine on its own...
            ("R2-2", "CHAITRA", "F", 202, "C1F_REG_L", null),    // ...but not for two
            ("R2-3", "DEEPA", "F", 999, "C1F_REG_L", null)));
        await AllotmentImport.CheckAgainstDbAsync(t.Db, file, TestDb.Year);
        Assert.Contains(file.Errors, e => e.Message.Contains("R1-1 was already imported"));
        Assert.Contains(file.Errors, e => e.Message.Contains("school 202 has 1 vacant C1F_REG_L seat(s) but 3 students"));
        Assert.Contains(file.Errors, e => e.Message.Contains("school 999 is not in the seat matrix"));
    }

    [Fact]
    public async Task Places_each_student_on_a_matching_vacant_seat()
    {
        using var t = new TestDb();
        await t.SeedAsync();
        var round = await t.ImportRoundAsync(
            ("A1", "ANITHA", "F", 202, "C1F_REG_L", null),
            ("A2", "BHAVYA", "F", 202, "C1F_REG_L", null),
            ("A3", "RAVI", "M", 101, "STMAL", "A6"));
        Assert.Equal(1, round.Number);
        var seats = await t.Db.Allotments.Select(a => a.SeatId).ToListAsync();
        Assert.Equal(3, seats.Distinct().Count());
        Assert.Equal("A6", (await t.AllotmentAsync("A3")).SubGroup);
        Assert.All(await t.Db.Allotments.ToListAsync(), a => Assert.Equal(AllotmentStatus.Allotted, a.Status));
    }
}

public class AdmissionRuleTests
{
    private static async Task<TestDb> WithRoundAsync()
    {
        var t = new TestDb();
        await t.SeedAsync();
        await t.ImportRoundAsync(
            ("A1", "ANITHA", "F", 202, "C1F_REG_L", null),
            ("A2", "BHAVYA", "F", 202, "SCBFEL", "E1"),
            ("A3", "RAVI", "M", 101, "STMAL", "A6"),
            ("A4", "GOWRI", "F", 101, "GMFCL", "C2"));
        return t;
    }

    [Fact]
    public async Task School_admits_its_allotted_student()
    {
        using var t = await WithRoundAsync();
        var a = await t.AllotmentAsync("A1");
        await t.Service.AdmitAsync(a.Id, t.GoodAdmission(), TestDb.School(202));
        a = await t.AllotmentAsync("A1");
        Assert.Equal(AllotmentStatus.Admitted, a.Status);
        Assert.Equal("9845012345", a.ParentMobile);
        Assert.Equal("school202", a.UpdatedBy);
        var audit = await t.Db.Audit.SingleAsync(x => x.Action == "Admitted");
        Assert.Equal(202, audit.SchoolCode);
        Assert.Contains("Allotted → Admitted, SATS 123456789", audit.Details);
    }

    [Fact]
    public async Task A_school_cannot_see_or_change_another_schools_student()
    {
        using var t = await WithRoundAsync();
        var a = await t.AllotmentAsync("A1");
        var ex = await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.AdmitAsync(a.Id, t.GoodAdmission(), TestDb.School(101)));
        Assert.Equal("Student not found.", ex.Message);
    }

    [Fact]
    public async Task District_and_division_officers_can_only_view()
    {
        using var t = await WithRoundAsync();
        var a = await t.AllotmentAsync("A1");
        await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.AdmitAsync(a.Id, t.GoodAdmission(), TestDb.District("MYSURU")));
        await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.MarkNotReportedAsync(a.Id, null, TestDb.Division("Mysuru")));
    }

    [Theory]
    [InlineData("12AB", "9845012345", true, true, true, "SATS ID")]
    [InlineData("123456789", "12345", true, true, true, "10-digit mobile")]
    [InlineData("123456789", "5845012345", true, true, true, "10-digit mobile")]
    [InlineData("123456789", "9845012345", false, true, true, "caste certificate")]
    [InlineData("123456789", "9845012345", true, false, true, "income certificate")]
    public async Task Admission_needs_valid_details(string sats, string mobile, bool caste, bool income, bool special, string expected)
    {
        using var t = await WithRoundAsync();
        var a = await t.AllotmentAsync("A1");
        var ex = await Assert.ThrowsAsync<AdmissionRuleException>(() =>
            t.Service.AdmitAsync(a.Id, new AdmitDetails(sats, t.Today, caste, income, special, mobile), TestDb.School(202)));
        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public async Task Special_seats_need_the_special_certificate_and_GM_seats_do_not_need_caste()
    {
        using var t = await WithRoundAsync();
        var gm = await t.AllotmentAsync("A4");
        var ex = await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.AdmitAsync(gm.Id,
            new AdmitDetails("111111111", t.Today, false, true, false, "9845012345"), TestDb.School(101)));
        Assert.Contains("special category C certificate", ex.Message);
        await t.Service.AdmitAsync(gm.Id, new AdmitDetails("111111111", t.Today, false, true, true, "9845012345"), TestDb.School(101));
    }

    [Fact]
    public async Task The_same_SATS_ID_cannot_be_admitted_twice()
    {
        using var t = await WithRoundAsync();
        await t.Service.AdmitAsync((await t.AllotmentAsync("A1")).Id, t.GoodAdmission("555555555"), TestDb.School(202));
        var a3 = (await t.AllotmentAsync("A3")).Id;
        var ex = await Assert.ThrowsAsync<AdmissionRuleException>(() =>
            t.Service.AdmitAsync(a3, t.GoodAdmission("555555555"), TestDb.School(101)));
        Assert.Contains("already used for a student admitted in school 202", ex.Message);
    }

    [Fact]
    public async Task Admission_date_cannot_be_in_the_future_or_before_the_round()
    {
        using var t = await WithRoundAsync();
        var id = (await t.AllotmentAsync("A1")).Id;
        await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.AdmitAsync(id, t.GoodAdmission() with { AdmittedOn = t.Today.AddDays(1) }, TestDb.School(202)));
        await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.AdmitAsync(id, t.GoodAdmission() with { AdmittedOn = t.Today.AddDays(-1) }, TestDb.School(202)));
    }

    [Fact]
    public async Task After_the_round_closes_only_head_office_can_change_status()
    {
        using var t = await WithRoundAsync();
        var id = (await t.AllotmentAsync("A1")).Id;
        t.Clock.Now = t.Clock.Now.AddDays(8);
        var ex = await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.MarkNotReportedAsync(id, null, TestDb.School(202)));
        Assert.Contains("is closed", ex.Message);
        await t.Service.MarkNotReportedAsync(id, "Did not come", TestDb.HeadOffice);
        Assert.Equal(AllotmentStatus.NotReported, (await t.AllotmentAsync("A1")).Status);
    }

    [Fact]
    public async Task Head_office_can_close_a_round_early()
    {
        using var t = await WithRoundAsync();
        var round = await t.Db.Rounds.SingleAsync();
        round.ClosedByHeadOffice = true;
        await t.Db.SaveChangesAsync();
        await Assert.ThrowsAsync<AdmissionRuleException>(async () =>
            await t.Service.AdmitAsync((await t.AllotmentAsync("A1")).Id, t.GoodAdmission(), TestDb.School(202)));
    }

    [Fact]
    public async Task A_student_who_does_not_join_frees_the_seat_for_the_next_round()
    {
        using var t = await WithRoundAsync();
        await t.Service.MarkNotReportedAsync((await t.AllotmentAsync("A1")).Id, null, TestDb.School(202));
        await Assert.ThrowsAsync<AdmissionRuleException>(async () =>
            await t.Service.MarkDeclinedAsync((await t.AllotmentAsync("A3")).Id, "  ", TestDb.School(101)));

        var round2 = await t.ImportRoundAsync(("B1", "CHAITRA", "F", 202, "C1F_REG_L", null), ("B2", "DIVYA", "F", 202, "C1F_REG_L", null));
        Assert.Equal(2, round2.Number);
        // The seat A1 gave up is used again, and the school had two C1F_REG_L seats in all.
        Assert.Equal((await t.AllotmentAsync("A1")).SeatId, (await t.AllotmentAsync("B1")).SeatId);

        // A1 cannot be admitted later: their seat now belongs to B1.
        var ex = await Assert.ThrowsAsync<AdmissionRuleException>(async () =>
            await t.Service.AdmitAsync((await t.AllotmentAsync("A1")).Id, t.GoodAdmission(), TestDb.School(202)));
        Assert.Contains("given to another student", ex.Message);
    }

    [Fact]
    public async Task An_admitted_student_who_leaves_frees_the_seat()
    {
        using var t = await WithRoundAsync();
        var id = (await t.AllotmentAsync("A1")).Id;
        await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.MarkLeftAsync(id, t.Today, "Moved", TestDb.School(202)));
        await t.Service.AdmitAsync(id, t.GoodAdmission(), TestDb.School(202));
        await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.MarkNotReportedAsync(id, null, TestDb.School(202)));
        await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.MarkLeftAsync(id, t.Today, "", TestDb.School(202)));
        await t.Service.MarkLeftAsync(id, t.Today, "Family moved to another state", TestDb.School(202));

        var facts = await t.Reports.FactsAsync(TestDb.Year, TestDb.HeadOffice);
        var seatId = (await t.AllotmentAsync("A1")).SeatId;
        var seat = facts.Single(f => f.SeatId == seatId);
        Assert.Equal(SeatState.Vacant, seat.State);
        Assert.Equal(1, seat.LeftCount);
    }

    [Fact]
    public async Task Head_office_can_reset_a_mistaken_status()
    {
        using var t = await WithRoundAsync();
        var id = (await t.AllotmentAsync("A1")).Id;
        await t.Service.MarkNotReportedAsync(id, null, TestDb.School(202));
        await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.ResetAsync(id, TestDb.School(202)));
        await t.Service.ResetAsync(id, TestDb.HeadOffice);
        Assert.Equal(AllotmentStatus.Allotted, (await t.AllotmentAsync("A1")).Status);
    }
}

public class SeatConversionAndReportTests
{
    [Fact]
    public async Task Vacant_special_seats_become_regular_seats_of_the_same_kind()
    {
        using var t = new TestDb();
        await t.SeedAsync();
        await t.ImportRoundAsync(("A2", "BHAVYA", "F", 202, "SCBFEL", "E1"));

        Assert.Equal(3, await t.Service.ConvertVacantSpecialSeatsAsync(TestDb.Year, TestDb.HeadOffice, dryRun: true));
        await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.ConvertVacantSpecialSeatsAsync(TestDb.Year, TestDb.School(202)));
        Assert.Equal(3, await t.Service.ConvertVacantSpecialSeatsAsync(TestDb.Year, TestDb.HeadOffice));

        var converted = await t.Db.Seats.SingleAsync(s => s.SchoolCode == 202 && s.MatrixNo == 4);
        Assert.Equal("3BF_REG_N", converted.Code.ToString());
        Assert.Equal("D", converted.OriginalGroup);
        Assert.Equal("E", (await t.Db.Seats.SingleAsync(s => s.SchoolCode == 202 && s.MatrixNo == 3)).Group); // held seat stays special

        // A regular student can now be allotted to the converted seat.
        await t.ImportRoundAsync(("B1", "KAVYA", "F", 202, "3BF_REG_N", null));

        // The special category report still shows the D seat, as converted.
        var report = Reports.SpecialGroupReport(await t.Reports.FactsAsync(TestDb.Year, TestDb.HeadOffice));
        var d = report.Single(r => r.District == "MYSURU" && r.Group == "D");
        Assert.Equal((1, 0, 0, 1), (d.Seats, d.Allotted, d.Admitted, d.Converted));
    }

    [Fact]
    public async Task A_round_closed_by_head_office_on_its_first_day_counts_as_closed()
    {
        using var t = new TestDb();
        await t.SeedAsync();
        await t.ImportRoundAsync(("A1", "ANITHA", "F", 202, "C1F_REG_L", null));
        var round = await t.Db.Rounds.SingleAsync();
        Assert.Empty(await t.Reports.ClosedRoundIdsAsync(TestDb.Year));

        round.OpensOn = DateOnly.FromDateTime(t.Clock.Now.UtcDateTime);   // opened today
        round.ClosedByHeadOffice = true;
        await t.Db.SaveChangesAsync();
        Assert.Contains(round.Id, await t.Reports.ClosedRoundIdsAsync(TestDb.Year));
        var facts = await t.Reports.FactsAsync(TestDb.Year, TestDb.HeadOffice);
        Assert.Equal(1, Reports.Total(facts, await t.Reports.ClosedRoundIdsAsync(TestDb.Year)).Overdue);
    }

    [Fact]
    public async Task Totals_add_up_at_every_level_and_respect_the_users_area()
    {
        using var t = new TestDb();
        await t.SeedAsync();
        await t.ImportRoundAsync(("A1", "ANITHA", "F", 202, "C1F_REG_L", null), ("A2", "BHAVYA", "F", 202, "SCBFEL", "E1"), ("A3", "RAVI", "M", 101, "STMAL", "A6"));
        await t.Service.AdmitAsync((await t.AllotmentAsync("A2")).Id, t.GoodAdmission(), TestDb.School(202));
        await t.Service.MarkNotReportedAsync((await t.AllotmentAsync("A3")).Id, null, TestDb.School(101));
        t.Clock.Now = t.Clock.Now.AddDays(10); // round 1 closed; A1 is still waiting
        var closed = await t.Reports.ClosedRoundIdsAsync(TestDb.Year);

        var all = await t.Reports.FactsAsync(TestDb.Year, TestDb.HeadOffice);
        var total = Reports.Total(all, closed);
        Assert.Equal((8, 1, 1, 6, 1, 1), (total.Seats, total.Allotted, total.Admitted, total.Vacant, total.NotJoined, total.Overdue));
        var byDivision = Reports.TallyBy(all, f => f.Division, f => f.Division, closed);
        Assert.Equal(total.Seats, byDivision.Sum(x => x.Seats));
        Assert.Equal(total.Admitted, byDivision.Sum(x => x.Admitted));
        var grid = Reports.CategoryByGroup(all, closed);
        Assert.Equal(8, grid[("ALL", "ALL")].Seats);
        Assert.Equal(1, grid[("SC-B", "E")].Admitted);
        Assert.Equal(1, Reports.SpecialGroupReport(all).Single(r => r.Group == "E").AdmittedBySubGroup["E1"]);

        Assert.Equal(4, (await t.Reports.FactsAsync(TestDb.Year, TestDb.District("MYSURU"))).Count);
        Assert.Empty(await t.Reports.FactsAsync(TestDb.Year, TestDb.Division("Kalaburagi")));
        Assert.All(await t.Reports.FactsAsync(TestDb.Year, TestDb.School(101)), f => Assert.Equal(101, f.SchoolCode));
    }
}
