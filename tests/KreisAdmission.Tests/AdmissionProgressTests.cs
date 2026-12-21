using KreisAdmission.Core.Domain;
using KreisAdmission.Core.Services;

namespace KreisAdmission.Tests;

/// <summary>The officers' day-by-day chart and their list of cases to check.</summary>
public class AdmissionProgressTests
{
    private static async Task<TestDb> WithRoundAsync()
    {
        var t = new TestDb();
        await t.SeedAsync();
        await t.ImportRoundAsync(
            ("A1", "ANITHA", "F", 202, "C1F_REG_L", null),
            ("A2", "BHAGYA", "F", 202, "C1F_REG_L", null),
            ("B1", "CHANDRU", "M", 101, "2AM_REG_L", null));
        return t;
    }

    private static AdmissionProgress Progress(TestDb t) => new(t.Db, t.Clock);

    [Fact]
    public async Task The_chart_counts_admissions_and_students_who_did_not_join_by_day()
    {
        using var t = await WithRoundAsync();
        await t.AdmitAsync((await t.AllotmentAsync("A1")).Id, t.GoodAdmission("111111111"), TestDb.School(202));
        t.Clock.Now = t.Clock.Now.AddDays(1);
        await t.Service.MarkNotReportedAsync((await t.AllotmentAsync("A2")).Id, "Called the parent 3 times, no answer", TestDb.School(202));

        var days = await Progress(t).DailyAsync(TestDb.Year, TestDb.HeadOffice, null, null, days: 3);
        Assert.Equal(3, days.Count);
        Assert.Equal(t.Today, days[^1].Day);
        Assert.Equal((1, 0), (days[1].Admitted, days[1].NotJoined));
        Assert.Equal((0, 1), (days[2].Admitted, days[2].NotJoined));
        Assert.Equal((0, 0), (days[0].Admitted, days[0].NotJoined));
    }

    [Fact]
    public async Task Cases_to_check_list_students_who_did_not_join_and_long_waits_with_no_reason()
    {
        using var t = await WithRoundAsync();
        await t.Service.MarkNotReportedAsync((await t.AllotmentAsync("A2")).Id, "Called the parent 3 times, no answer", TestDb.School(202));
        await t.Service.SetWaitingReasonAsync((await t.AllotmentAsync("B1")).Id, WaitingReason.CertificatesAwaited, null, TestDb.School(101));
        t.Clock.Now = t.Clock.Now.AddDays(AdmissionProgress.LongWaitDays + 1);

        var cases = await Progress(t).ExceptionsAsync(TestDb.Year, TestDb.HeadOffice, null, null);
        var notJoined = Assert.Single(cases, c => c.Kind == AdmissionProgress.NotJoined);
        Assert.Equal("A2", notJoined.AllotmentNo);
        Assert.Contains("no answer", notJoined.Details);
        // A1 waits with no reason; B1 waits too, but the school said why.
        var wait = Assert.Single(cases, c => c.Kind == AdmissionProgress.LongWait);
        Assert.Equal("A1", wait.AllotmentNo);
    }

    [Fact]
    public async Task A_reset_by_head_office_is_listed()
    {
        using var t = await WithRoundAsync();
        var id = (await t.AllotmentAsync("A2")).Id;
        await t.Service.MarkNotReportedAsync(id, "Called the parent 3 times, no answer", TestDb.School(202));
        await t.Service.ResetAsync(id, TestDb.HeadOffice);

        var cases = await Progress(t).ExceptionsAsync(TestDb.Year, TestDb.HeadOffice, null, null);
        Assert.Contains(cases, c => c.Kind == AdmissionProgress.Reset && c.AllotmentNo == "A2");
        Assert.DoesNotContain(cases, c => c.Kind == AdmissionProgress.NotJoined);
    }

    [Fact]
    public async Task A_district_officer_sees_only_their_district()
    {
        using var t = await WithRoundAsync();
        await t.Service.MarkNotReportedAsync((await t.AllotmentAsync("A2")).Id, "Called the parent 3 times, no answer", TestDb.School(202));
        await t.Service.MarkNotReportedAsync((await t.AllotmentAsync("B1")).Id, "Parent said the child joined elsewhere", TestDb.School(101));

        var p = Progress(t);
        var cases = await p.ExceptionsAsync(TestDb.Year, TestDb.District("BAGALKOTE"), null, null);
        Assert.Equal("B1", Assert.Single(cases).AllotmentNo);
        // Asking for another district does not widen the officer's area.
        Assert.Empty(await p.ExceptionsAsync(TestDb.Year, TestDb.District("BAGALKOTE"), "MYSURU", null));
        var days = await p.DailyAsync(TestDb.Year, TestDb.District("BAGALKOTE"), null, null);
        Assert.Equal(1, days.Sum(d => d.NotJoined));
    }
}
