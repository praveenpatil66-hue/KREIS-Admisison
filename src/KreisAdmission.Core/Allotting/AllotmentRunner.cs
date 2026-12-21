using System.Security.Cryptography;
using System.Text;
using KreisAdmission.Core.Data;
using KreisAdmission.Core.Domain;
using KreisAdmission.Core.Services;
using Microsoft.EntityFrameworkCore;

namespace KreisAdmission.Core.Allotting;

/// <summary>What to run: a state round (head office) or a district round (that district's officer).</summary>
public sealed record RunRequest(string Year, RoundKind Kind, string? District = null, bool IncludeNotReported = false);

public sealed record PreviewLine(int StudentId, string ApplicationNo, int Rank, string Name, char Gender, string Category, string? SpecialClaim,
    int School, string SchoolName, string SchoolDistrict, int SeatId, string SeatCode, int OptionNo, int OptionCount, int? MovedFromSchool);

public sealed record UnallottedLine(int StudentId, string ApplicationNo, int Rank, string Name, char Gender, string Category,
    string? SpecialClaim, string District, string Taluk, int OptionCount, string Reason);

public sealed record RunPreview(
    RunRequest Request,
    string Fingerprint,
    int Students,
    int Upgraders,
    int SeatsInPlay,
    IReadOnlyList<PreviewLine> Allotted,
    IReadOnlyList<UnallottedLine> Unallotted,
    int KeptSeat)
{
    public int Moved => Allotted.Count(a => a.MovedFromSchool is not null);
}

public sealed class SettingKeys
{
    public static string HandedOver(string year) => $"HandedOverToDistricts:{year}";
}

/// <summary>Runs merit allotment rounds on the database: preview, then confirm.</summary>
public sealed class AllotmentRunner(AdmissionDb db, TimeProvider clock)
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<bool> HandedOverAsync(string year) =>
        await db.Settings.AnyAsync(s => s.Key == SettingKeys.HandedOver(year) && s.Value != "");

    /// <summary>Head office ends the state rounds; district officers can run their own rounds from now on.</summary>
    public async Task HandOverAsync(string year, AreaScope who)
    {
        if (!who.IsHeadOffice) throw new AdmissionRuleException("Only head office can hand over to districts.");
        if (await HandedOverAsync(year)) return;
        var key = SettingKeys.HandedOver(year);
        var s = await db.Settings.FindAsync(key);
        if (s is null) db.Settings.Add(new Setting { Key = key, Value = Now.ToString("O") });
        else s.Value = Now.ToString("O");
        db.Audit.Add(new AuditEntry { At = Now, User = who.UserName, Action = "HandedOverToDistricts", Entity = "Setting", EntityId = year });
        await db.SaveChangesAsync();
    }

    private async Task CheckAllowedAsync(RunRequest req, AreaScope who)
    {
        var handedOver = await HandedOverAsync(req.Year);
        if (req.Kind == RoundKind.State)
        {
            if (!who.IsHeadOffice) throw new AdmissionRuleException("Only head office can run a state round.");
            if (handedOver) throw new AdmissionRuleException("State rounds are over: allotment has been handed over to districts.");
        }
        else
        {
            if (string.IsNullOrWhiteSpace(req.District)) throw new AdmissionRuleException("Choose the district.");
            if (!(who.IsHeadOffice || (who.Role == Roles.District && string.Equals(who.District, req.District, StringComparison.OrdinalIgnoreCase))))
                throw new AdmissionRuleException("You can run allotment only for your own district.");
            if (!handedOver) throw new AdmissionRuleException("District rounds start after head office hands over to districts.");
        }
        if (!await db.KeaStudents.AnyAsync(k => k.Year == req.Year))
            throw new AdmissionRuleException("Import the KEA student list first.");
    }

    private sealed record Loaded(
        List<EngineSchool> Schools, Dictionary<int, (string Name, string District)> SchoolInfo, List<EngineSeat> Seats,
        List<EngineStudent> Students, Dictionary<int, KeaStudent> Kea, Dictionary<int, int> HoldingSchool, bool SpecialMayTakeRegular,
        Func<int, bool> InRound, string Fingerprint);

    private async Task<Loaded> LoadAsync(RunRequest req)
    {
        var schoolRows = await db.Schools.AsNoTracking().Select(s => new { s.Code, s.Name, s.District, s.Taluk }).ToListAsync();
        var schools = schoolRows.Select(s => new EngineSchool(s.Code, s.District, s.Taluk)).ToList();
        var info = schoolRows.ToDictionary(s => s.Code, s => (s.Name, s.District));
        var seatRows = await db.Seats.AsNoTracking().Where(s => s.Year == req.Year)
            .Select(s => new { s.Id, s.SchoolCode, s.Category, s.ScInternal, s.Gender, s.Group, s.Locality, s.MatrixNo, s.ConvertedAt })
            .ToListAsync();
        var allotments = await db.Allotments.AsNoTracking().Where(a => a.Year == req.Year)
            .Select(a => new { a.Id, a.SeatId, a.KeaStudentId, a.Status, a.WantsUpgrade, a.OptionNo }).ToListAsync();
        var kea = await db.KeaStudents.AsNoTracking().Where(k => k.Year == req.Year).ToListAsync();

        Func<int, bool> inRound = req.Kind == RoundKind.State
            ? _ => true
            : code => info.TryGetValue(code, out var i) && string.Equals(i.District, req.District, StringComparison.OrdinalIgnoreCase);

        var holding = allotments.Where(a => a.Status is AllotmentStatus.Allotted or AllotmentStatus.Admitted).ToList();
        var heldSeats = holding.Select(a => a.SeatId).ToHashSet();
        var holdingByStudent = holding.Where(a => a.KeaStudentId != null).GroupBy(a => a.KeaStudentId!.Value).ToDictionary(g => g.Key, g => g.First());
        var droppedOut = allotments.Where(a => a.KeaStudentId != null &&
                a.Status is AllotmentStatus.NotReported or AllotmentStatus.Declined or AllotmentStatus.Left)
            .Select(a => a.KeaStudentId!.Value).ToHashSet();
        var seatSchool = seatRows.ToDictionary(s => s.Id, s => s.SchoolCode);

        var students = new List<EngineStudent>();
        var holdingSchool = new Dictionary<int, int>();
        var inPlay = new HashSet<int>(seatRows.Where(s => !heldSeats.Contains(s.Id) && inRound(s.SchoolCode)).Select(s => s.Id));
        foreach (var k in kea)
        {
            if (req.Kind == RoundKind.District && !string.Equals(k.District, req.District, StringComparison.OrdinalIgnoreCase)) continue;
            var options = k.OptionList;
            EngineHolding? h = null;
            if (holdingByStudent.TryGetValue(k.Id, out var a))
            {
                if (a.Status != AllotmentStatus.Admitted || !a.WantsUpgrade) continue;
                var optionNo = a.OptionNo ?? (options.ToList().IndexOf(seatSchool[a.SeatId]) + 1);
                if (optionNo <= 1) continue;
                h = new EngineHolding(a.Id, a.SeatId, optionNo);
                inPlay.Add(a.SeatId);
                holdingSchool[k.Id] = seatSchool[a.SeatId];
            }
            else if (droppedOut.Contains(k.Id) && !(req.Kind == RoundKind.District && req.IncludeNotReported)) continue;
            students.Add(new EngineStudent(k.Id, k.Rank, k.Gender, k.Category, k.ScInternal, k.SpecialGroup, k.District, k.Taluk, options, h));
        }
        var seats = seatRows.Where(s => inPlay.Contains(s.Id))
            .Select(s => new EngineSeat(s.Id, s.SchoolCode, s.Category, s.ScInternal, s.Gender, s.Group, s.Locality, s.MatrixNo)).ToList();
        var specialMayTakeRegular = seatRows.Any(s => s.ConvertedAt != null);

        // Everything the result depends on; a preview can be confirmed only if none of it changed.
        var sb = new StringBuilder($"{req.Year}|{req.Kind}|{req.District}|{req.IncludeNotReported}|");
        foreach (var s in seatRows.OrderBy(s => s.Id)) sb.Append(s.Id).Append(s.Group).Append(';');
        foreach (var a in allotments.OrderBy(a => a.Id)) sb.Append(a.Id).Append(':').Append((int)a.Status).Append(a.WantsUpgrade ? 'u' : '-').Append(';');
        foreach (var k in kea.OrderBy(k => k.Id)) sb.Append(k.Id).Append(':').Append(k.ImportedAt.Ticks).Append(';');
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())))[..32];

        return new Loaded(schools, info, seats, students, kea.ToDictionary(k => k.Id), holdingSchool, specialMayTakeRegular, inRound, fingerprint);
    }

    public async Task<RunPreview> PreviewAsync(RunRequest req, AreaScope who)
    {
        await CheckAllowedAsync(req, who);
        var l = await LoadAsync(req);
        return Build(req, l, MeritEngine.Run(l.Schools, l.Seats, l.Students, l.InRound, l.SpecialMayTakeRegular));
    }

    private static RunPreview Build(RunRequest req, Loaded l, EngineResult r)
    {
        var seatById = l.Seats.ToDictionary(s => s.Id);
        var allotted = r.Placements.Select(p =>
        {
            var k = l.Kea[p.StudentId];
            var seat = seatById[p.SeatId];
            var info = l.SchoolInfo[p.School];
            return new PreviewLine(k.Id, k.ApplicationNo, k.Rank, k.Name, k.Gender, k.ReportCategory, k.SpecialClaim, p.School, info.Name, info.District,
                p.SeatId, new SeatCode(seat.Category, seat.ScInternal, seat.Gender, seat.Group, seat.Locality).ToString(), p.OptionNo,
                k.OptionList.Count, p.MovedFromAllotmentId is null ? null : l.HoldingSchool[k.Id]);
        }).ToList();
        var unallotted = r.Unallotted.Select(u =>
        {
            var k = l.Kea[u.StudentId];
            return new UnallottedLine(k.Id, k.ApplicationNo, k.Rank, k.Name, k.Gender, k.ReportCategory, k.SpecialClaim, k.District, k.Taluk,
                k.OptionList.Count, u.Reason);
        }).ToList();
        return new RunPreview(req, l.Fingerprint, l.Students.Count, l.Students.Count(s => s.Holding is not null), l.Seats.Count,
            allotted, unallotted, r.KeptSeat.Count);
    }

    /// <summary>
    /// Runs the round again and saves it, if nothing changed since the preview with <paramref name="fingerprint"/>.
    /// Every allotted student shows in the school's login at once.
    /// </summary>
    public async Task<(Round Round, RunPreview Result)> ConfirmAsync(RunRequest req, string fingerprint, string? roundName,
        DateOnly opensOn, DateOnly closesOn, AreaScope who)
    {
        await CheckAllowedAsync(req, who);
        if (closesOn < opensOn) throw new AdmissionRuleException("The closing date is before the opening date.");
        await using var tx = await db.Database.BeginTransactionAsync();
        var l = await LoadAsync(req);
        if (l.Fingerprint != fingerprint)
            throw new AdmissionRuleException("Seats or students changed after this preview was made. Make a fresh preview and check it again.");
        var result = Build(req, l, MeritEngine.Run(l.Schools, l.Seats, l.Students, l.InRound, l.SpecialMayTakeRegular));
        if (result.Allotted.Count == 0) throw new AdmissionRuleException("This round would allot no student, so it was not saved.");

        var now = Now;
        var number = (await db.Rounds.Where(r => r.Year == req.Year).MaxAsync(r => (int?)r.Number) ?? 0) + 1;
        var districtRounds = req.Kind == RoundKind.District
            ? await db.Rounds.CountAsync(r => r.Year == req.Year && r.Kind == RoundKind.District && r.District == req.District) : 0;
        var stateRounds = req.Kind == RoundKind.State ? await db.Rounds.CountAsync(r => r.Year == req.Year && r.Kind == RoundKind.State) : 0;
        var defaultName = req.Kind == RoundKind.State
            ? $"State round {stateRounds + 1}"
            : $"{System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(req.District!.ToLowerInvariant())} district round {districtRounds + 1}";
        var round = new Round
        {
            Year = req.Year, Number = number, Name = string.IsNullOrWhiteSpace(roundName) ? defaultName : roundName.Trim()[..Math.Min(roundName.Trim().Length, 100)],
            OpensOn = opensOn, ClosesOn = closesOn, ImportedAt = now, ImportedBy = who.UserName, Kind = req.Kind,
            District = req.Kind == RoundKind.District ? req.District : null,
        };
        db.Rounds.Add(round);

        var moving = result.Allotted.Where(a => a.MovedFromSchool is not null).Select(a => a.StudentId).ToHashSet();
        var oldAllotments = moving.Count == 0 ? [] : await db.Allotments
            .Where(a => a.Year == req.Year && a.KeaStudentId != null && moving.Contains(a.KeaStudentId.Value) && a.Status == AllotmentStatus.Admitted)
            .Include(a => a.Seat).ToListAsync();
        foreach (var old in oldAllotments)
        {
            var to = result.Allotted.First(x => x.StudentId == old.KeaStudentId);
            old.Status = AllotmentStatus.Upgraded;
            old.Reason = $"Moved to option {to.OptionNo} (school {to.School}) in {round.Name}";
            old.UpdatedAt = now;
            old.UpdatedBy = who.UserName;
            db.Audit.Add(new AuditEntry
            {
                At = now, User = who.UserName, Action = "MovedToHigherOption", Entity = "Allotment", EntityId = old.AllotmentNo,
                SchoolCode = old.Seat!.SchoolCode, Details = $"to school {to.School}, option {to.OptionNo}, {round.Name}",
            });
        }

        foreach (var p in result.Allotted)
        {
            var k = l.Kea[p.StudentId];
            var group = p.SeatCode.Length > 0 && SeatCode.TryParse(p.SeatCode, out var code) ? code.Group : SeatCode.Regular;
            db.Allotments.Add(new Domain.Allotment
            {
                Round = round, SeatId = p.SeatId, Year = req.Year, AllotmentNo = $"{k.ApplicationNo}/{number}", StudentName = k.Name,
                Gender = k.Gender, KeaStudentId = k.Id, Rank = k.Rank, OptionNo = p.OptionNo, OptionCount = p.OptionCount,
                SubGroup = group != SeatCode.Regular ? k.SpecialClaim : null, ParentMobile = k.ParentMobile, DateOfBirth = k.DateOfBirth,
                Status = AllotmentStatus.Allotted, UpdatedAt = now, UpdatedBy = who.UserName,
            });
        }

        var reasons = result.Unallotted.ToDictionary(u => u.StudentId, u => u.Reason);
        var touched = result.Allotted.Select(a => a.StudentId).Concat(reasons.Keys).ToList();
        foreach (var chunk in touched.Chunk(2000))
            foreach (var k in await db.KeaStudents.Where(k => chunk.Contains(k.Id)).ToListAsync())
                k.LastReason = reasons.GetValueOrDefault(k.Id);

        db.Audit.Add(new AuditEntry
        {
            At = now, User = who.UserName, Action = "AllotmentConfirmed", Entity = "Round", EntityId = $"{req.Year} #{number}",
            Details = $"{round.Name}: {result.Allotted.Count} allotted ({result.Moved} moved up), {result.Unallotted.Count} without a seat, " +
                      $"open {opensOn:yyyy-MM-dd} to {closesOn:yyyy-MM-dd}",
        });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return (round, result);
    }
}
