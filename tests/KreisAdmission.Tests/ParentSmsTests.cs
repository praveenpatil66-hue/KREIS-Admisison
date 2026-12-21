using KreisAdmission.Core.Domain;
using KreisAdmission.Core.Services;
using Microsoft.EntityFrameworkCore;

namespace KreisAdmission.Tests;

/// <summary>SMS to parents: seat allotted, admission confirmed, and "did not join".</summary>
public class ParentSmsTests
{
    private static async Task<TestDb> WithRoundAsync()
    {
        var t = new TestDb();
        await t.SeedAsync();
        await t.ImportRoundAsync(("A1", "ANITHA", "F", 202, "C1F_REG_L", null), ("A2", "BHAGYA", "F", 202, "C1F_REG_L", null));
        await t.Db.Allotments.Where(a => a.AllotmentNo == "A1").ExecuteUpdateAsync(u => u.SetProperty(a => a.ParentMobile, "9876543210"));
        await t.Db.Allotments.Where(a => a.AllotmentNo == "A2").ExecuteUpdateAsync(u => u.SetProperty(a => a.ParentMobile, "12345"));
        t.Db.ChangeTracker.Clear();
        return t;
    }

    private static Task<List<ParentSms>> MessagesAsync(TestDb t) => t.Db.ParentMessages.AsNoTracking().OrderBy(m => m.Id).ToListAsync();

    [Fact]
    public async Task Parents_with_a_mobile_are_told_once_that_a_seat_is_allotted()
    {
        using var t = await WithRoundAsync();
        Assert.Equal(1, await t.ParentMessages.QueueAllottedAsync());
        Assert.Equal(0, await t.ParentMessages.QueueAllottedAsync()); // not twice

        var m = Assert.Single(await MessagesAsync(t));
        Assert.Equal(ParentSmsKind.Allotted, m.Kind);
        Assert.Contains("ANITHA", m.Text);
        Assert.Contains("202 HUNSUR", m.Text);
        Assert.Contains(t.Today.AddDays(7).ToString("dd-MM-yyyy"), m.Text);
        Assert.Equal(1, await t.ParentMessages.WithoutMobileAsync()); // A2's number is not usable

        Assert.Equal(1, await t.ParentMessages.SendDueAsync());
        Assert.Equal(("9876543210", m.Text), t.Sms.Sent.Single());
        Assert.Equal("T-ALLOT", t.Sms.Templates.Single());
        Assert.Equal(ParentSmsStatus.Sent, (await MessagesAsync(t)).Single().Status);
    }

    [Fact]
    public async Task No_allotted_message_before_the_round_opens()
    {
        using var t = await WithRoundAsync();
        await t.Db.Rounds.ExecuteUpdateAsync(u => u.SetProperty(r => r.OpensOn, t.Today.AddDays(2)));
        Assert.Equal(0, await t.ParentMessages.QueueAllottedAsync());
    }

    [Fact]
    public async Task Admission_and_did_not_join_are_queued_with_the_change()
    {
        using var t = await WithRoundAsync();
        await t.AdmitAsync((await t.AllotmentAsync("A1")).Id, t.GoodAdmission(), TestDb.School(202));
        await t.Service.MarkNotReportedAsync((await t.AllotmentAsync("A2")).Id, "Called 3 times, no answer", TestDb.School(202));

        var all = await MessagesAsync(t);
        var admitted = Assert.Single(all, m => m.Kind == ParentSmsKind.Admitted);
        Assert.Contains("confirmed on " + t.Today.ToString("dd-MM-yyyy"), admitted.Text);
        // A2 had no usable number from KEA, so there is nobody to tell.
        Assert.DoesNotContain(all, m => m.Kind == ParentSmsKind.NotJoined);

        await t.Db.Allotments.Where(a => a.AllotmentNo == "A2").ExecuteUpdateAsync(u => u.SetProperty(a => a.ParentMobile, "9123456789"));
        t.Db.ChangeTracker.Clear();
        await t.Service.ResetAsync((await t.AllotmentAsync("A2")).Id, TestDb.HeadOffice);
        await t.Service.MarkDeclinedAsync((await t.AllotmentAsync("A2")).Id, "Family moving away", TestDb.School(202));
        var notJoined = Assert.Single(await MessagesAsync(t), m => m.Kind == ParentSmsKind.NotJoined);
        Assert.Equal("9123456789", notJoined.Mobile);
        Assert.Contains("080-22223333", notJoined.Text);
        Assert.Contains("BHAGYA", notJoined.Text);
    }

    [Fact]
    public async Task A_failed_message_is_tried_again_later_then_marked_failed()
    {
        using var t = await WithRoundAsync();
        await t.ParentMessages.QueueAllottedAsync();
        t.Sms.Fail = true;
        Assert.Equal(0, await t.ParentMessages.SendDueAsync());
        Assert.Equal(0, await t.ParentMessages.SendDueAsync()); // too soon to try again
        Assert.Equal(1, (await MessagesAsync(t)).Single().Tries);

        for (var i = 0; i < ParentMessages.MaxTries; i++)
        {
            t.Clock.Now = t.Clock.Now.Add(ParentMessages.RetryStep * ParentMessages.MaxTries);
            await t.ParentMessages.SendDueAsync();
        }
        var m = (await MessagesAsync(t)).Single();
        Assert.Equal(ParentSmsStatus.Failed, m.Status);
        Assert.Equal(ParentMessages.MaxTries, m.Tries);

        await Assert.ThrowsAsync<AdmissionRuleException>(() => t.ParentMessages.RetryFailedAsync(TestDb.District("MYSURU")));
        Assert.Equal(1, await t.ParentMessages.RetryFailedAsync(TestDb.HeadOffice));
        t.Sms.Fail = false;
        Assert.Equal(1, await t.ParentMessages.SendDueAsync());
    }

    [Fact]
    public async Task A_message_is_held_until_its_DLT_template_is_set()
    {
        using var t = await WithRoundAsync();
        t.SmsOptions.AllottedTemplateId = null;
        await t.ParentMessages.QueueAllottedAsync();
        Assert.Equal(0, await t.ParentMessages.SendDueAsync());
        Assert.Equal(ParentSmsStatus.Queued, (await MessagesAsync(t)).Single().Status);
        t.SmsOptions.AllottedTemplateId = "T-ALLOT";
        Assert.Equal(1, await t.ParentMessages.SendDueAsync());
    }

    [Fact]
    public async Task Nothing_is_queued_when_parent_messages_are_switched_off()
    {
        using var t = await WithRoundAsync();
        t.SmsOptions.ParentMessages = false;
        Assert.Equal(0, await t.ParentMessages.QueueAllottedAsync());
        await t.AdmitAsync((await t.AllotmentAsync("A1")).Id, t.GoodAdmission(), TestDb.School(202));
        Assert.Empty(await MessagesAsync(t));
    }
}
