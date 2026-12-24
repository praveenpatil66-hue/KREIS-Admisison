using System.Security.Cryptography;
using System.Text;
using KreisAdmission.Core.Data;
using KreisAdmission.Core.Domain;
using KreisAdmission.Core.Services;
using Microsoft.EntityFrameworkCore;

namespace KreisAdmission.Core.Allotting;

/// <summary>
/// What to run: a state round (head office), a district round (that district's officer), or a division round
/// (head office; <see cref="District"/> then holds the division name).
/// </summary>
public sealed record RunRequest(string Year, RoundKind Kind, string? District = null, bool IncludeNotReported = false);

/// <param name="Rank">KEA rank in the student's district; null for a special applicant who did not write the exam.</param>
public sealed record PreviewLine(int StudentId, string ApplicationNo, int? Rank, string Name, char Gender, string Category, string? SpecialClaim,
    int School, string SchoolName, string SchoolDistrict, int SeatId, string SeatCode, int OptionNo, int OptionCount, int? MovedFromSchool,
    string District = "", decimal? Marks = null, bool SameMarks = false);

public sealed record UnallottedLine(int StudentId, string ApplicationNo, int? Rank, string Name, char Gender, string Category,
    string? SpecialClaim, string District, string Taluk, int OptionCount, string Reason, decimal? Marks = null, bool SameMarks = false);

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
        if (req.Kind == RoundKind.Division)
        {
            if (!who.IsHeadOffice) throw new AdmissionRuleException("Only head office can run a division round.");
            if (Divisions.Find(req.District) is null) throw new AdmissionRuleException("Choose the division.");
            if (!handedOver) throw new AdmissionRuleException("The division round comes after the district rounds.");
        }
        else if (req.Kind == RoundKind.State)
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
        if (!await db.KeaStudents.AnyAsync(k => k.Year == req.Year) && !await db.SpecialApplications.AnyAsync(a => a.Year == req.Year))
            throw new AdmissionRuleException("Import the KEA student list first.");
    }

    /// <summary>One child taking part: from KEA's list, from the special register, or both (a special applicant who also wrote the exam).</summary>
    private sealed record Participant(int EngineId, string ApplicationNo, int? Rank, string Name, char Gender, string Category, string? ScInternal,
        string ReportCategory, string? Claims, string District, string Taluk, IReadOnlyList<int> Options, string? ParentMobile, DateOnly? DateOfBirth,
        KeaStudent? Kea, SpecialApplication? Special);

    private sealed record Loaded(
        List<EngineSchool> Schools, Dictionary<int, (string Name, string District)> SchoolInfo, List<EngineSeat> Seats,
        List<EngineStudent> Students, Dictionary<int, Participant> People, Dictionary<int, int> HoldingSchool,
        Func<int, bool> InRound, string Fingerprint);

    /// <summary>Engine id of a register-only child: negative, so it never clashes with a KEA student's id.</summary>
    private static int SpecialId(int applicationId) => -applicationId;

    private async Task<Loaded> LoadAsync(RunRequest req)
    {
        var schoolRows = await db.Schools.AsNoTracking().Select(s => new { s.Code, s.Name, s.District, s.Taluk }).ToListAsync();
        var schools = schoolRows.Select(s => new EngineSchool(s.Code, s.District, s.Taluk)).ToList();
        var info = schoolRows.ToDictionary(s => s.Code, s => (s.Name, s.District));
        var seatRows = await db.Seats.AsNoTracking().Where(s => s.Year == req.Year)
            .Select(s => new { s.Id, s.SchoolCode, s.Category, s.ScInternal, s.Gender, s.Group, s.Locality, s.MatrixNo, s.ConvertedAt, s.OriginalGroup, s.IsExtra })
            .ToListAsync();
        var allotments = await db.Allotments.AsNoTracking().Where(a => a.Year == req.Year)
            .Select(a => new { a.Id, a.SeatId, a.KeaStudentId, a.SpecialApplicationId, a.Status, a.WantsUpgrade, a.OptionNo }).ToListAsync();
        var kea = await db.KeaStudents.AsNoTracking().Where(k => k.Year == req.Year).ToListAsync();
        var register = await db.SpecialApplications.AsNoTracking().Where(a => a.Year == req.Year).ToListAsync();

        var division = req.Kind == RoundKind.Division ? Divisions.Find(req.District) : null;
        bool InArea(string district) => req.Kind switch
        {
            RoundKind.State => true,
            RoundKind.Division => Divisions.DistrictToDivision.TryGetValue(district, out var d) && d == division,
            _ => string.Equals(district, req.District, StringComparison.OrdinalIgnoreCase),
        };
        Func<int, bool> inRound = code => info.TryGetValue(code, out var i) && InArea(i.District);

        // Who is who: KEA students keep their id; a register child who wrote the exam is the same child as their KEA record.
        var keaByNo = kea.ToDictionary(k => k.ApplicationNo, StringComparer.OrdinalIgnoreCase);
        var people = new Dictionary<int, Participant>();
        var specialForKea = register.Where(a => a.KeaApplicationNo is not null && a.DocumentsVerified && keaByNo.ContainsKey(a.KeaApplicationNo))
            .GroupBy(a => keaByNo[a.KeaApplicationNo!].Id).ToDictionary(g => g.Key, g => g.First());
        foreach (var k in kea)
        {
            var app = specialForKea.GetValueOrDefault(k.Id);
            var claims = string.Join(",", Claims.List(k.SpecialClaim).Concat(Claims.List(app?.Claims)).Distinct());
            people[k.Id] = new Participant(k.Id, k.ApplicationNo, k.Rank, k.Name, k.Gender, k.Category, k.ScInternal, k.ReportCategory,
                claims.Length == 0 ? null : claims, k.District, k.Taluk, k.OptionList, k.ParentMobile ?? app?.ParentMobile, k.DateOfBirth ?? app?.DateOfBirth, k, app);
        }
        foreach (var a in register.Where(a => a.KeaApplicationNo is null || !keaByNo.ContainsKey(a.KeaApplicationNo)))
        {
            if (!a.DocumentsVerified) continue;
            people[SpecialId(a.Id)] = new Participant(SpecialId(a.Id), a.ApplicationNo, null, a.Name, a.Gender, a.Category, a.ScInternal, a.ReportCategory,
                a.Claims, a.District, a.Taluk, a.OptionList, a.ParentMobile, a.DateOfBirth, null, a);
        }
        int EngineIdOf(int? keaId, int? specialId) =>
            keaId ?? (specialId is { } s ? (people.ContainsKey(SpecialId(s)) ? SpecialId(s) : specialForKea.FirstOrDefault(x => x.Value.Id == s).Key) : 0);

        // The queue for special seats, district by district: children who wrote the exam first (by KEA rank), then by time received.
        var specialOrder = people.Values.Where(p => p.Claims is not null)
            .OrderBy(p => p.District).ThenBy(p => p.Rank is null ? 1 : 0).ThenBy(p => p.Rank ?? 0)
            .ThenBy(p => p.Special?.ReceivedAt ?? DateTime.MaxValue).ThenBy(p => p.ApplicationNo, StringComparer.OrdinalIgnoreCase)
            .Select((p, i) => (p.EngineId, i + 1)).ToDictionary(x => x.EngineId, x => x.Item2);
        if (division is not null)
            // Across a division: exam-takers first (ranks are district-wise, so equal ranks go district by district), then by time received.
            specialOrder = people.Values.Where(p => p.Claims is not null)
                .OrderBy(p => p.Rank is null ? 1 : 0).ThenBy(p => p.Rank ?? 0).ThenBy(p => p.District)
                .ThenBy(p => p.Special?.ReceivedAt ?? DateTime.MaxValue).ThenBy(p => p.ApplicationNo, StringComparer.OrdinalIgnoreCase)
                .Select((p, i) => (p.EngineId, i + 1)).ToDictionary(x => x.EngineId, x => x.Item2);

        var holding = allotments.Where(a => a.Status is AllotmentStatus.Allotted or AllotmentStatus.Admitted).ToList();
        var heldSeats = holding.Select(a => a.SeatId).ToHashSet();
        var holdingByStudent = holding.Select(a => (Id: EngineIdOf(a.KeaStudentId, a.SpecialApplicationId), A: a)).Where(x => x.Id != 0)
            .GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.First().A);
        var droppedOut = allotments.Where(a => a.Status is AllotmentStatus.NotReported or AllotmentStatus.Declined or AllotmentStatus.Left)
            .Select(a => EngineIdOf(a.KeaStudentId, a.SpecialApplicationId)).Where(id => id != 0).ToHashSet();
        var seatSchool = seatRows.ToDictionary(s => s.Id, s => s.SchoolCode);

        var students = new List<EngineStudent>();
        var holdingSchool = new Dictionary<int, int>();
        // Extra seats (staff children) are outside the merit rounds.
        // The division round fills special seats only (GO 27-04-2026): a regular seat is never offered there.
        var inPlay = new HashSet<int>(seatRows.Where(s => !s.IsExtra && !heldSeats.Contains(s.Id) && inRound(s.SchoolCode)
            && (division is null || s.Group != SeatCode.Regular)).Select(s => s.Id));
        foreach (var p in people.Values)
        {
            if (req.Kind != RoundKind.State && !InArea(p.District)) continue;
            // The division round is for special children only, and only those still without a seat.
            if (division is not null && (p.Claims is null || holdingByStudent.ContainsKey(p.EngineId))) continue;
            EngineHolding? h = null;
            var options = p.Options;
            if (division is not null)
                // Their own schools first, then every school of the nearest other districts of the division.
                options = [.. p.Options, .. Divisions.OthersNearestFirst(p.District)
                    .SelectMany(d => info.Where(i => string.Equals(i.Value.District, d, StringComparison.OrdinalIgnoreCase)).Select(i => i.Key).Order())
                    .Where(c => !p.Options.Contains(c))];
            if (holdingByStudent.TryGetValue(p.EngineId, out var a))
            {
                if (a.Status != AllotmentStatus.Admitted || !a.WantsUpgrade || !seatSchool.ContainsKey(a.SeatId)) continue;
                var optionNo = a.OptionNo ?? (p.Options.ToList().IndexOf(seatSchool[a.SeatId]) + 1);
                if (optionNo <= 1) continue;
                h = new EngineHolding(a.Id, a.SeatId, optionNo);
                inPlay.Add(a.SeatId);
                holdingSchool[p.EngineId] = seatSchool[a.SeatId];
            }
            else if (droppedOut.Contains(p.EngineId) && !(req.Kind != RoundKind.State && req.IncludeNotReported)) continue;
            students.Add(new EngineStudent(p.EngineId, p.Rank, p.Gender, p.Category, p.ScInternal, Claims.Groups(p.Claims), p.District, p.Taluk,
                options, h, specialOrder.TryGetValue(p.EngineId, out var o) ? o : null));
        }
        var seats = seatRows.Where(s => inPlay.Contains(s.Id))
            .Select(s => new EngineSeat(s.Id, s.SchoolCode, s.Category, s.ScInternal, s.Gender, s.Group, s.Locality, s.MatrixNo)).ToList();

        // Everything the result depends on; a preview can be confirmed only if none of it changed.
        var sb = new StringBuilder($"{req.Year}|{req.Kind}|{req.District}|{req.IncludeNotReported}|");
        foreach (var s in seatRows.OrderBy(s => s.Id)) sb.Append(s.Id).Append(s.Group).Append(s.Category).Append(s.ScInternal).Append(s.Gender).Append(';');
        foreach (var a in allotments.OrderBy(a => a.Id)) sb.Append(a.Id).Append(':').Append((int)a.Status).Append(a.WantsUpgrade ? 'u' : '-').Append(';');
        foreach (var k in kea.OrderBy(k => k.Id)) sb.Append(k.Id).Append(':').Append(k.ImportedAt.Ticks).Append(';');
        foreach (var a in register.OrderBy(a => a.Id)) sb.Append('s').Append(a.Id).Append(':').Append(a.ImportedAt.Ticks).Append(';');
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())))[..32];

        return new Loaded(schools, info, seats, students, people, holdingSchool, inRound, fingerprint);
    }

    public async Task<RunPreview> PreviewAsync(RunRequest req, AreaScope who)
    {
        await CheckAllowedAsync(req, who);
        var l = await LoadAsync(req);
        return Build(req, l, Engine(req, l));
    }

    /// <summary>
    /// State rounds: each special seat only for its own group. District and division rounds (GO 27-04-2026): a special seat
    /// no child of its group takes goes to another special group; the division round also opens local seats to children of other districts.
    /// </summary>
    private static EngineResult Engine(RunRequest req, Loaded l) =>
        MeritEngine.Run(l.Schools, l.Seats, l.Students, l.InRound,
            otherSpecialGroups: req.Kind != RoundKind.State, anyLocality: req.Kind == RoundKind.Division);

    private static RunPreview Build(RunRequest req, Loaded l, EngineResult r)
    {
        var seatById = l.Seats.ToDictionary(s => s.Id);
        // Children whose marks equal another child's in their district: their order came from the tie-break.
        var tiedMarks = l.People.Values.Where(k => k.Kea?.Marks is not null)
            .GroupBy(k => (k.District, k.Kea!.Marks)).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        bool Tied(Participant k) => k.Kea?.Marks is not null && tiedMarks.Contains((k.District, k.Kea.Marks));
        var allotted = r.Placements.Select(p =>
        {
            var k = l.People[p.StudentId];
            var seat = seatById[p.SeatId];
            var info = l.SchoolInfo[p.School];
            return new PreviewLine(k.EngineId, k.ApplicationNo, k.Rank, k.Name, k.Gender, k.ReportCategory, k.Claims, p.School, info.Name, info.District,
                p.SeatId, new SeatCode(seat.Category, seat.ScInternal, seat.Gender, seat.Group, seat.Locality).ToString(),
                p.OptionNo > k.Options.Count ? 0 : p.OptionNo,
                k.Options.Count, p.MovedFromAllotmentId is null ? null : l.HoldingSchool[k.EngineId], k.District, k.Kea?.Marks, Tied(k));
        }).ToList();
        var unallotted = r.Unallotted.Select(u =>
        {
            var k = l.People[u.StudentId];
            return new UnallottedLine(k.EngineId, k.ApplicationNo, k.Rank, k.Name, k.Gender, k.ReportCategory, k.Claims, k.District, k.Taluk,
                k.Options.Count, u.Reason, k.Kea?.Marks, Tied(k));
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
        var result = Build(req, l, Engine(req, l));
        if (result.Allotted.Count == 0) throw new AdmissionRuleException("This round would allot no student, so it was not saved.");

        var now = Now;
        var number = (await db.Rounds.Where(r => r.Year == req.Year).MaxAsync(r => (int?)r.Number) ?? 0) + 1;
        var districtRounds = req.Kind is RoundKind.District or RoundKind.Division
            ? await db.Rounds.CountAsync(r => r.Year == req.Year && r.Kind == req.Kind && r.District == req.District) : 0;
        var stateRounds = req.Kind == RoundKind.State ? await db.Rounds.CountAsync(r => r.Year == req.Year && r.Kind == RoundKind.State) : 0;
        var place = req.District is null ? "" : System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(req.District.ToLowerInvariant());
        var defaultName = req.Kind switch
        {
            RoundKind.State => $"State round {stateRounds + 1}",
            RoundKind.Division => $"{place} division round {districtRounds + 1} (special seats)",
            _ => $"{place} district round {districtRounds + 1}",
        };
        var round = new Round
        {
            Year = req.Year, Number = number, Name = string.IsNullOrWhiteSpace(roundName) ? defaultName : roundName.Trim()[..Math.Min(roundName.Trim().Length, 100)],
            OpensOn = opensOn, ClosesOn = closesOn, ImportedAt = now, ImportedBy = who.UserName, Kind = req.Kind,
            District = req.Kind == RoundKind.District ? req.District : req.Kind == RoundKind.Division ? Divisions.Find(req.District) : null,
        };
        db.Rounds.Add(round);

        var moving = result.Allotted.Where(a => a.MovedFromSchool is not null).ToDictionary(a => a.StudentId);
        var movingKea = moving.Keys.Where(id => l.People[id].Kea is not null).Select(id => l.People[id].Kea!.Id).ToList();
        var movingSpecial = moving.Keys.Where(id => l.People[id].Kea is null).Select(id => l.People[id].Special!.Id).ToList();
        var oldAllotments = moving.Count == 0 ? [] : await db.Allotments
            .Where(a => a.Year == req.Year && a.Status == AllotmentStatus.Admitted &&
                        ((a.KeaStudentId != null && movingKea.Contains(a.KeaStudentId.Value)) ||
                         (a.KeaStudentId == null && a.SpecialApplicationId != null && movingSpecial.Contains(a.SpecialApplicationId.Value))))
            .Include(a => a.Seat).ToListAsync();
        foreach (var old in oldAllotments)
        {
            var to = old.KeaStudentId is { } kid ? moving[kid] : moving[SpecialId(old.SpecialApplicationId!.Value)];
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
            var k = l.People[p.StudentId];
            var group = SeatCode.TryParse(p.SeatCode, out var code) ? code.Group : SeatCode.Regular;
            db.Allotments.Add(new Domain.Allotment
            {
                Round = round, SeatId = p.SeatId, Year = req.Year,
                AllotmentNo = k.Kea is not null ? $"{k.ApplicationNo}/{number}" : $"SP-{k.ApplicationNo}/{number}",
                StudentName = k.Name, Gender = k.Gender, KeaStudentId = k.Kea?.Id, SpecialApplicationId = k.Special?.Id,
                Rank = k.Rank, OptionNo = p.OptionNo == 0 ? null : p.OptionNo, OptionCount = p.OptionCount,
                SubGroup = group != SeatCode.Regular ? Claims.For(k.Claims, group) : null, ParentMobile = k.ParentMobile, DateOfBirth = k.DateOfBirth,
                Status = AllotmentStatus.Allotted, UpdatedAt = now, UpdatedBy = who.UserName,
            });
        }

        var reasons = result.Unallotted.ToDictionary(u => u.StudentId, u => u.Reason);
        var touched = result.Allotted.Select(a => a.StudentId).Concat(reasons.Keys).Select(id => l.People[id]).ToList();
        var keaIds = touched.Where(p => p.Kea is not null).Select(p => p.Kea!.Id).ToList();
        foreach (var chunk in keaIds.Chunk(2000))
            foreach (var k in await db.KeaStudents.Where(k => chunk.Contains(k.Id)).ToListAsync())
                k.LastReason = reasons.GetValueOrDefault(k.Id);
        var specialIds = touched.Where(p => p.Special is not null).ToDictionary(p => p.Special!.Id, p => p.EngineId);
        foreach (var chunk in specialIds.Keys.Chunk(2000))
            foreach (var a in await db.SpecialApplications.Where(a => chunk.Contains(a.Id)).ToListAsync())
                a.LastReason = reasons.GetValueOrDefault(specialIds[a.Id]);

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
