using KreisAdmission.Core.Data;
using KreisAdmission.Core.Domain;
using Microsoft.EntityFrameworkCore;

namespace KreisAdmission.Core.Services;

/// <summary>One day of the admissions: students admitted that day, and students recorded as not joining.</summary>
public sealed record DayCount(DateOnly Day, int Admitted, int NotJoined);

/// <summary>Something an officer should look at: a student marked as not joining, a head office code, a long wait…</summary>
public sealed record ExceptionItem(string Kind, int AllotmentId, string AllotmentNo, string StudentName, int SchoolCode,
    string SchoolName, string District, DateTime At, string By, string? Details,
    AllotmentStatus? Status = null, int? Days = null, int? Step = null);

/// <summary>
/// How admissions are moving, for the officers' dashboards: day by day, and the cases that need a look.
/// Every query is held to the user's area, and narrowed to a district or division when one is given.
/// </summary>
public sealed class AdmissionProgress(AdmissionDb db, TimeProvider clock)
{
    public const string NotJoined = "NotJoined";
    public const string HeadOfficeCode = "HeadOfficeCode";
    public const string AdmittedByHeadOffice = "AdmittedByHeadOffice";
    public const string Reset = "Reset";
    public const string LongWait = "LongWait";
    /// <summary>A student waiting this many days after the round opened, with no reason from the school, is listed.</summary>
    public const int LongWaitDays = 5;

    public DateOnly Today => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);

    private IQueryable<Allotment> Area(string year, AreaScope scope, string? district, string? division)
    {
        var q = scope.Allotments(db.Allotments).Where(a => a.Year == year);
        if (district is not null) q = q.Where(a => a.Seat!.School!.District == district);
        else if (division is not null) q = q.Where(a => a.Seat!.School!.Division == division);
        return q;
    }

    /// <summary>The last <paramref name="days"/> days, oldest first, including days with nothing.</summary>
    public async Task<List<DayCount>> DailyAsync(string year, AreaScope scope, string? district, string? division, int days = 21)
    {
        var from = Today.AddDays(-(days - 1));
        var q = Area(year, scope, district, division);
        var admitted = await q.Where(a => a.AdmittedOn != null && a.AdmittedOn >= from).Select(a => a.AdmittedOn!.Value).ToListAsync();
        var fromTime = from.ToDateTime(TimeOnly.MinValue);
        var notJoined = await q.Where(a => (a.Status == AllotmentStatus.NotReported || a.Status == AllotmentStatus.Declined) && a.UpdatedAt >= fromTime)
            .Select(a => a.UpdatedAt).ToListAsync();
        var a1 = admitted.GroupBy(d => d).ToDictionary(g => g.Key, g => g.Count());
        var n1 = notJoined.GroupBy(t => DateOnly.FromDateTime(t.ToLocalTime())).ToDictionary(g => g.Key, g => g.Count());
        return Enumerable.Range(0, days).Select(i => from.AddDays(i))
            .Select(d => new DayCount(d, a1.GetValueOrDefault(d), n1.GetValueOrDefault(d))).ToList();
    }

    /// <summary>Cases an officer should check, newest first.</summary>
    public async Task<List<ExceptionItem>> ExceptionsAsync(string year, AreaScope scope, string? district, string? division)
    {
        var q = Area(year, scope, district, division);
        var items = new List<ExceptionItem>();

        var notJoined = await q.Where(a => a.Status == AllotmentStatus.NotReported || a.Status == AllotmentStatus.Declined)
            .Select(a => new { a.Id, a.AllotmentNo, a.StudentName, a.Seat!.SchoolCode, School = a.Seat.School!.Name, a.Seat.School.District, a.UpdatedAt, a.UpdatedBy, a.Status, a.Reason })
            .ToListAsync();
        items.AddRange(notJoined.Select(a => new ExceptionItem(NotJoined, a.Id, a.AllotmentNo, a.StudentName, a.SchoolCode, a.School, a.District,
            a.UpdatedAt, a.UpdatedBy, a.Reason, Status: a.Status)));

        var ids = q.Select(a => a.Id);
        var codes = await db.AdmissionOtps.Where(o => o.Source == OtpSource.HeadOffice && ids.Contains(o.AllotmentId))
            .Join(db.Allotments, o => o.AllotmentId, a => a.Id, (o, a) => new { o, a.AllotmentNo, a.StudentName, a.Seat!.SchoolCode, School = a.Seat.School!.Name, a.Seat.School.District })
            .ToListAsync();
        items.AddRange(codes.Select(c => new ExceptionItem(HeadOfficeCode, c.o.AllotmentId, c.AllotmentNo, c.StudentName, c.SchoolCode, c.School, c.District,
            c.o.CreatedAt, c.o.CreatedBy, c.o.Reason)));

        var byHo = await q.Where(a => a.ConfirmedBy == "HeadOffice" && a.Status == AllotmentStatus.Admitted)
            .Select(a => new { a.Id, a.AllotmentNo, a.StudentName, a.Seat!.SchoolCode, School = a.Seat.School!.Name, a.Seat.School.District, a.UpdatedAt, a.UpdatedBy })
            .ToListAsync();
        items.AddRange(byHo.Select(a => new ExceptionItem(AdmittedByHeadOffice, a.Id, a.AllotmentNo, a.StudentName, a.SchoolCode, a.School, a.District,
            a.UpdatedAt, a.UpdatedBy, null)));

        var inArea = await q.Select(a => new { a.Id, a.AllotmentNo, a.StudentName, a.Seat!.SchoolCode, School = a.Seat.School!.Name, a.Seat.School.District })
            .ToListAsync();
        var byNo = inArea.GroupBy(a => (a.AllotmentNo, a.SchoolCode)).ToDictionary(g => g.Key, g => g.First());
        var schools = inArea.Select(a => a.SchoolCode).Distinct().ToList();
        var resets = await db.Audit.Where(x => x.Action == "Reset" && x.Entity == "Allotment" && x.SchoolCode != null && schools.Contains(x.SchoolCode.Value))
            .ToListAsync();
        foreach (var r in resets)
            if (byNo.TryGetValue((r.EntityId ?? "", r.SchoolCode!.Value), out var a))
                items.Add(new ExceptionItem(Reset, a.Id, a.AllotmentNo, a.StudentName, a.SchoolCode, a.School, a.District, r.At, r.User, r.Details));

        var waitFrom = Today.AddDays(-LongWaitDays);
        var waiting = await q.Where(a => a.Status == AllotmentStatus.Allotted && a.WaitingReason == null && a.Round!.OpensOn <= waitFrom && !a.Round.ClosedByHeadOffice && a.Round.ClosesOn >= Today)
            .Select(a => new { a.Id, a.AllotmentNo, a.StudentName, a.Seat!.SchoolCode, School = a.Seat.School!.Name, a.Seat.School.District, a.Round!.OpensOn, a.DraftStep })
            .ToListAsync();
        items.AddRange(waiting.Select(a => new ExceptionItem(LongWait, a.Id, a.AllotmentNo, a.StudentName, a.SchoolCode, a.School, a.District,
            a.OpensOn.ToDateTime(TimeOnly.MinValue), "", null, Days: Today.DayNumber - a.OpensOn.DayNumber, Step: a.DraftStep)));

        return items.OrderByDescending(i => i.At).ToList();
    }
}
