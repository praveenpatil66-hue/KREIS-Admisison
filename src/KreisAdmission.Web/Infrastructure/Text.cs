using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using KreisAdmission.Core.Domain;

namespace KreisAdmission.Web.Infrastructure;

/// <summary>
/// Screen text in English and Kannada. Pages write English; when the user has chosen Kannada,
/// the Kannada from Resources/kn.json is shown instead (English is shown for any text not yet translated).
/// KREIS staff can correct the Kannada by editing that one file.
/// </summary>
public sealed class Text
{
    private readonly Dictionary<string, string> _kn;
    public IReadOnlyCollection<string> KannadaKeys => _kn.Keys;

    public Text(IWebHostEnvironment env)
    {
        var path = Path.Combine(env.ContentRootPath, "Resources", "kn.json");
        _kn = File.Exists(path)
            ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) ?? []
            : [];
    }

    public static bool IsKannada => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "kn";

    public string this[string english] => IsKannada && _kn.TryGetValue(english, out var k) && k.Length > 0 ? k : english;

    /// <summary>
    /// A round's name for the screen. Names the website gives rounds itself ("State round 2",
    /// "Gadag district round 1", ...) are shown in the chosen language; a name head office typed is shown as typed.
    /// </summary>
    public string Round(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || !IsKannada) return name ?? "";
        var n = name.Trim();
        Match m;
        if ((m = RoundPattern.State.Match(n)).Success) return F("State round {0}", m.Groups[1].Value);
        if ((m = RoundPattern.Division.Match(n)).Success)
            return F("{0} division round {1} (special seats)", KarnatakaMap.PlaceName(m.Groups[1].Value, true), m.Groups[2].Value);
        if ((m = RoundPattern.District.Match(n)).Success)
            return F("{0} district round {1}", KarnatakaMap.PlaceName(m.Groups[1].Value, true), m.Groups[2].Value);
        if ((m = RoundPattern.Plain.Match(n)).Success) return F("Round {0}", m.Groups[1].Value);
        return this[n];
    }

    private static class RoundPattern
    {
        public static readonly Regex State = new(@"^State round (\d+)$", RegexOptions.IgnoreCase);
        public static readonly Regex Division = new(@"^(.+) division round (\d+) \(special seats\)$", RegexOptions.IgnoreCase);
        public static readonly Regex District = new(@"^(.+) district round (\d+)$", RegexOptions.IgnoreCase);
        public static readonly Regex Plain = new(@"^Round (\d+)$", RegexOptions.IgnoreCase);
    }

    /// <summary>Text with {0}-style placeholders.</summary>
    public string F(string english, params object?[] args) => string.Format(CultureInfo.CurrentCulture, this[english], args);

    /// <summary>A broken admission rule in the reader's language, with its values filled in.</summary>
    public string Rule(KreisAdmission.Core.Services.AdmissionRuleException ex) => ex.Args.Length == 0 ? this[ex.Template] : F(ex.Template, ex.Args);

    /// <summary>Why a student is still waiting, in words.</summary>
    public string Waiting(WaitingReason r) => this[r switch
    {
        WaitingReason.ParentNotReached => "Parent not reached yet",
        WaitingReason.ParentAskedForTime => "Parent asked for a few days",
        WaitingReason.CertificatesAwaited => "Waiting for caste or income certificate",
        WaitingReason.ChildUnwell => "Child unwell",
        WaitingReason.ConsideringOtherSchool => "Parent thinking of another school",
        WaitingReason.OtpProblem => "OTP problem",
        _ => "Other",
    }];

    /// <summary>How far a waiting student's admission has got, in words.</summary>
    public string Progress(Allotment a) => a.Status != AllotmentStatus.Allotted ? Status(a.Status)
        : a.DraftStep == 0 ? this["Not started"]
        : F("Step {0} of {1} done", a.DraftStep, KreisAdmission.Core.Services.AdmissionService.AdmissionSteps);

    public string Status(AllotmentStatus s) => this[s switch
    {
        AllotmentStatus.Allotted => "Waiting",
        AllotmentStatus.Admitted => "Admitted",
        AllotmentStatus.NotReported => "Did not report",
        AllotmentStatus.Declined => "Declined",
        AllotmentStatus.Left => "Left the school",
        AllotmentStatus.Upgraded => "Moved to a higher option",
        _ => s.ToString(),
    }];

    /// <summary>Why a student got no seat in an allotment round.</summary>
    public string Reason(string? code) => code switch
    {
        null or "" => "",
        KreisAdmission.Core.Allotting.UnallottedReason.NoOptionInRound => this["None of the student's options is in this round."],
        KreisAdmission.Core.Allotting.UnallottedReason.NoMatchingSeat => this["No option has a seat for this student's category, gender, residence and special category."],
        KreisAdmission.Core.Allotting.UnallottedReason.AllTaken => this["Every matching seat in the student's options went to a better-ranked student."],
        _ => code,
    };

    public string Group(string g) => g == SeatCode.Regular ? this["Regular"] : F("Special {0}", g);

    public string GroupName(string g) =>
        SpecialGroups.Find(g) is { } sg ? (IsKannada ? sg.Kannada : sg.English) : this["Regular"];

    public string SubGroupName(string? code) =>
        SpecialGroups.FindSub(code) is { } s ? $"{s.Code}: {(IsKannada ? s.Kannada : s.English)}" : "";

    public string Gender(char g) => g == 'F' ? this["Girl"] : this["Boy"];
    public string Locality(char l) => l == 'L' ? this["Local"] : this["Non-local"];

    /// <summary>Who a school is for: BOYS, GIRLS or CO-EDU in the seat matrix.</summary>
    public string SchoolType(string? type) => (type ?? "").ToUpperInvariant() switch
    {
        "BOYS" => this["Boys"],
        "GIRLS" => this["Girls"],
        _ => this["Co-ed"],
    };

    /// <summary>Boys' or girls' seat.</summary>
    public string SeatGender(char g) => g == 'F' ? this["Girls"] : this["Boys"];

    /// <summary>What a seat tag means, e.g. 2AFCL → "2A · Girls · Special C · Local".</summary>
    public string SeatMeaning(SeatCode c) => $"{c.ReportCategory} · {SeatGender(c.Gender)} · {Group(c.Group)} · {Locality(c.Locality)}";

    public string FileKind(FileKind k) => this[k switch
    {
        Core.Domain.FileKind.Photo => "Photo",
        Core.Domain.FileKind.CasteCertificate => "Caste certificate",
        Core.Domain.FileKind.IncomeCertificate => "Income certificate",
        Core.Domain.FileKind.SpecialCertificate => "Special category certificate",
        Core.Domain.FileKind.TransferCertificate => "Transfer certificate (TC)",
        Core.Domain.FileKind.BirthCertificate => "Birth certificate",
        _ => k.ToString(),
    }];
}
