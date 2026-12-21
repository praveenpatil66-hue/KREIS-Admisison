using KreisAdmission.Core.Domain;
using KreisAdmission.Core.Services;
using KreisAdmission.Web.Infrastructure;

namespace KreisAdmission.Tests;

/// <summary>The principal's step-by-step admission, the admission date, and the reasons a student is still waiting.</summary>
public class AdmissionStepTests
{
    private static async Task<TestDb> WithRoundAsync()
    {
        var t = new TestDb();
        await t.SeedAsync();
        await t.ImportRoundAsync(("A1", "ANITHA", "F", 202, "C1F_REG_L", null), ("A2", "BHAGYA", "F", 202, "C1F_REG_L", null));
        return t;
    }

    [Fact]
    public async Task Each_step_is_checked_and_saved_but_the_student_stays_waiting_until_the_OTP()
    {
        using var t = await WithRoundAsync();
        var school = TestDb.School(202);
        var id = (await t.AllotmentAsync("A1")).Id;
        var d = t.GoodAdmission();

        var ex = await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.SaveStepAsync(id, 1, d with { DateOfBirth = null }, school));
        Assert.Contains("dd-mm-yyyy", ex.Template);
        await t.Service.SaveStepAsync(id, 1, d, school);
        await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.SaveStepAsync(id, 2, d with { GuardianMobile = "123" }, school));
        await t.Service.SaveStepAsync(id, 2, d, school);
        await t.Service.SaveStepAsync(id, 3, d, school);
        await t.Service.SaveStepAsync(id, 4, d, school);
        await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.SaveStepAsync(id, 5, d, school)); // no photo yet
        await t.UploadPhotoAsync(id);
        await t.Service.SaveStepAsync(id, 5, d, school);

        var a = await t.AllotmentAsync("A1");
        Assert.Equal(AllotmentStatus.Allotted, a.Status);
        Assert.Equal(5, a.DraftStep);
        Assert.Equal(t.Today, a.ReportedOn);
        Assert.Equal("RAMAPPA", a.FatherName);
        Assert.Equal("587101", a.Pin);

        await t.AdmitAsync(id, d, school);
        a = await t.AllotmentAsync("A1");
        Assert.Equal(AllotmentStatus.Admitted, a.Status);
        Assert.Equal(AdmissionService.AdmissionSteps, a.DraftStep);
    }

    [Fact]
    public async Task A_school_cannot_back_date_an_admission()
    {
        using var t = await WithRoundAsync();
        var id = (await t.AllotmentAsync("A1")).Id;
        await t.AdmitAsync(id, t.GoodAdmission() with { AdmittedOn = t.Today.AddDays(-3) }, TestDb.School(202));
        Assert.Equal(t.Today, (await t.AllotmentAsync("A1")).AdmittedOn);
    }

    [Fact]
    public async Task Did_not_report_needs_the_schools_reason()
    {
        using var t = await WithRoundAsync();
        var id = (await t.AllotmentAsync("A1")).Id;
        var ex = await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.MarkNotReportedAsync(id, " ", TestDb.School(202)));
        Assert.Contains("reach the parent", ex.Template);
        await t.Service.MarkNotReportedAsync(id, "Called 3 times on 12-06 and 14-06, no answer", TestDb.School(202));
        Assert.Equal(AllotmentStatus.NotReported, (await t.AllotmentAsync("A1")).Status);
    }

    [Fact]
    public async Task The_school_records_why_a_student_is_still_waiting()
    {
        using var t = await WithRoundAsync();
        var school = TestDb.School(202);
        var id = (await t.AllotmentAsync("A2")).Id;
        await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.SetWaitingReasonAsync(id, WaitingReason.Other, null, school));
        await t.Service.SetWaitingReasonAsync(id, WaitingReason.CertificatesAwaited, null, school);
        var a = await t.AllotmentAsync("A2");
        Assert.Equal(WaitingReason.CertificatesAwaited, a.WaitingReason);
        Assert.NotNull(a.WaitingReasonAt);
        // Another school cannot touch it, and the reason is cleared once the student is admitted.
        await Assert.ThrowsAsync<AdmissionRuleException>(() => t.Service.SetWaitingReasonAsync(id, WaitingReason.ChildUnwell, null, TestDb.School(101)));
        await t.AdmitAsync(id, t.GoodAdmission("223456789"), school);
        Assert.Null((await t.AllotmentAsync("A2")).WaitingReason);
    }

    [Theory]
    [InlineData("14-06-2016")]
    [InlineData("14/06/2016")]
    [InlineData("14.06.2016")]
    [InlineData("14062016")]
    [InlineData("4-6-2016", 4)]
    [InlineData("2016-06-14")]
    public void Dates_are_read_as_day_month_year(string typed, int day = 14)
    {
        var d = DateBinder.Parse(typed);
        Assert.Equal(new DateOnly(2016, 6, day), d);
    }

    [Fact]
    public void A_month_day_date_is_not_taken_as_day_month() => Assert.Null(DateBinder.Parse("06-14-2016"));
}
