using KreisAdmission.Core.Data;
using KreisAdmission.Core.Domain;
using Microsoft.EntityFrameworkCore;

namespace KreisAdmission.Core.Services;

/// <summary>Counts for head office's SMS page.</summary>
public sealed record ParentSmsCount(ParentSmsKind Kind, ParentSmsStatus Status, int Count);

/// <summary>
/// SMS to parents. Messages are queued in the database together with the change they report, and sent later
/// by <see cref="SendDueAsync"/>, which the website calls every 30 seconds. A failed message is tried again
/// (after 5, 10, 15 and 20 minutes) and then marked failed for head office to look at.
/// </summary>
public sealed class ParentMessages(AdmissionDb db, TimeProvider clock, ISmsSender sms, SmsOptions options)
{
    public const int MaxTries = 5;
    public static readonly TimeSpan RetryStep = TimeSpan.FromMinutes(5);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private DateOnly Today => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);

    /// <summary>A 10-digit Indian mobile number, or null when there is none we can send to.</summary>
    public static string? Usable(string? mobile)
    {
        var m = AdmissionService.NormaliseMobile(mobile);
        return m is { Length: 10 } && m[0] >= '6' && m.All(char.IsDigit) ? m : null;
    }

    public static string SchoolLabel(Allotment a) => a.Seat?.School is { } s ? $"{s.Code} {s.Name}" : $"{a.Seat?.SchoolCode}";

    /// <summary>The message text, filled in from the settings (the wording must match the DLT-approved template).</summary>
    public static string Compose(SmsOptions o, ParentSmsKind kind, Allotment a, DateOnly date) => (kind switch
    {
        ParentSmsKind.Allotted => o.AllottedMessage,
        ParentSmsKind.Admitted => o.AdmittedMessage,
        _ => o.NotJoinedMessage,
    })
        .Replace("{student}", a.StudentName)
        .Replace("{allotment}", a.AllotmentNo)
        .Replace("{school}", SchoolLabel(a))
        .Replace("{date}", date.ToString("dd-MM-yyyy"))
        .Replace("{helpline}", string.IsNullOrWhiteSpace(o.Helpline) ? "KREIS head office" : o.Helpline.Trim());

    /// <summary>
    /// Adds a message for this student to the database context; it is saved with the caller's change.
    /// Nothing is added when parent messages are switched off or there is no usable mobile number.
    /// </summary>
    public static ParentSms? Queue(AdmissionDb db, SmsOptions o, ParentSmsKind kind, Allotment a, DateOnly date, DateTime now)
    {
        if (!o.ParentMessages || Usable(a.ParentMobile) is not { } mobile) return null;
        var m = new ParentSms { AllotmentId = a.Id, Kind = kind, Mobile = mobile, Text = Compose(o, kind, a, date), CreatedAt = now };
        db.ParentMessages.Add(m);
        return m;
    }

    /// <summary>
    /// Queues the "seat allotted" message for every student waiting in a round that is open today and has not had one.
    /// Works whichever way the students were allotted (state round, district round, staff children, file import).
    /// </summary>
    public async Task<int> QueueAllottedAsync(int max = 5000, CancellationToken ct = default)
    {
        if (!options.ParentMessages) return 0;
        var today = Today;
        var due = await db.Allotments
            .Include(a => a.Round).Include(a => a.Seat).ThenInclude(s => s!.School)
            .Where(a => a.Status == AllotmentStatus.Allotted && a.ParentMobile != null
                && !a.Round!.ClosedByHeadOffice && a.Round.OpensOn <= today && a.Round.ClosesOn >= today
                && !db.ParentMessages.Any(m => m.AllotmentId == a.Id && m.Kind == ParentSmsKind.Allotted))
            .OrderBy(a => a.Id).Take(max).ToListAsync(ct);
        var now = Now;
        var n = due.Count(a => Queue(db, options, ParentSmsKind.Allotted, a, a.Round!.ClosesOn, now) is not null);
        if (n > 0) await db.SaveChangesAsync(ct);
        return n;
    }

    /// <summary>Sends up to one batch of queued messages. Returns how many were sent (or logged on a test computer).</summary>
    public async Task<int> SendDueAsync(CancellationToken ct = default)
    {
        if (!options.ParentMessages) return 0;
        var now = Now;
        var ready = Enum.GetValues<ParentSmsKind>().Where(k => !sms.IsLive || !string.IsNullOrWhiteSpace(options.TemplateFor(k))).ToList();
        var candidates = await db.ParentMessages
            .Where(m => m.Status == ParentSmsStatus.Queued && ready.Contains(m.Kind))
            .OrderBy(m => m.LastTryAt != null).ThenBy(m => m.Id)
            .Take(Math.Max(1, options.BatchSize) * 2).ToListAsync(ct);
        var batch = candidates.Where(m => m.LastTryAt is null || m.LastTryAt <= now - RetryStep * m.Tries)
            .Take(Math.Max(1, options.BatchSize)).ToList();
        var sent = 0;
        foreach (var m in batch)
        {
            m.Tries++;
            m.LastTryAt = now;
            try
            {
                await sms.SendAsync(m.Mobile, m.Text, ct, options.TemplateFor(m.Kind));
                m.Status = sms.IsLive ? ParentSmsStatus.Sent : ParentSmsStatus.LoggedOnly;
                m.SentAt = now;
                m.Error = null;
                sent++;
            }
            catch (SmsException ex)
            {
                m.Error = ex.Message.Length > 200 ? ex.Message[..200] : ex.Message;
                if (m.Tries >= MaxTries) m.Status = ParentSmsStatus.Failed;
            }
        }
        if (batch.Count > 0) await db.SaveChangesAsync(ct);
        return sent;
    }

    /// <summary>Head office: put every failed message back in the queue.</summary>
    public async Task<int> RetryFailedAsync(AreaScope who)
    {
        if (!who.IsHeadOffice) throw new AdmissionRuleException("Only head office can do this.");
        var failed = await db.ParentMessages.Where(m => m.Status == ParentSmsStatus.Failed).ToListAsync();
        foreach (var m in failed) { m.Status = ParentSmsStatus.Queued; m.Tries = 0; m.LastTryAt = null; }
        db.Audit.Add(new AuditEntry { At = Now, User = who.UserName, Action = "ParentSmsRetried", Entity = "ParentSms", Details = $"{failed.Count} messages" });
        await db.SaveChangesAsync();
        return failed.Count;
    }

    public Task<List<ParentSmsCount>> CountsAsync() =>
        db.ParentMessages.GroupBy(m => new { m.Kind, m.Status })
            .Select(g => new ParentSmsCount(g.Key.Kind, g.Key.Status, g.Count())).ToListAsync();

    /// <summary>Students waiting in an open round with no usable parent mobile: their parents get no SMS.</summary>
    public async Task<int> WithoutMobileAsync()
    {
        var today = Today;
        var mobiles = await db.Allotments
            .Where(a => a.Status == AllotmentStatus.Allotted && !a.Round!.ClosedByHeadOffice && a.Round.OpensOn <= today && a.Round.ClosesOn >= today)
            .Select(a => a.ParentMobile).ToListAsync();
        return mobiles.Count(m => Usable(m) is null);
    }

    public Task<List<ParentSms>> RecentFailedAsync(int take = 50) =>
        db.ParentMessages.Include(m => m.Allotment).ThenInclude(a => a!.Seat)
            .Where(m => m.Status == ParentSmsStatus.Failed).OrderByDescending(m => m.LastTryAt).Take(take).ToListAsync();
}
