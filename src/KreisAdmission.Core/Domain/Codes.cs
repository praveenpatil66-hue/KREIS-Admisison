using System.Text.RegularExpressions;

namespace KreisAdmission.Core.Domain;

/// <summary>
/// A seat's allotted-category code as written in the KREIS seat matrix, e.g.
/// <c>C1M_REG_L</c> (C1, male, regular, local) or <c>SCAFCN</c> (SC internal A, female, special C, non-local).
/// Layout: student category + SC internal reservation (SC only) + gender + group (<c>_REG_</c> or A–E) + local/non-local.
/// </summary>
public readonly record struct SeatCode(string Category, string? ScInternal, char Gender, string Group, char Locality)
{
    public const string Regular = "REG";

    /// <summary>General merit: a GM seat is open to every child by merit (KREIS, 22-12-2026).</summary>
    public const string GeneralMerit = "GM";

    private static readonly Regex Pattern = new(
        @"^(2A|2B|3A|3B|C1|GM|SC|ST)([ABC]?)([MF])(_REG_|[A-E])([LN])$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public bool IsSpecial => Group != Regular;

    /// <summary>Social category as the KREIS reports show it: SC is split into SC-A, SC-B, SC-C.</summary>
    public string ReportCategory => Category == "SC" && ScInternal is not null ? $"SC-{ScInternal}" : Category;

    public override string ToString() =>
        $"{Category}{ScInternal}{Gender}{(Group == Regular ? "_REG_" : Group)}{Locality}";

    public SeatCode AsRegular() => this with { Group = Regular };

    public static bool TryParse(string? text, out SeatCode code)
    {
        code = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var m = Pattern.Match(text.Trim().ToUpperInvariant());
        if (!m.Success) return false;
        var cat = m.Groups[1].Value;
        var sc = m.Groups[2].Value;
        // SC internal reservation is only used with SC, and SC always carries one.
        if (cat == "SC" && sc.Length == 0) return false;
        if (cat != "SC" && sc.Length > 0) return false;
        var group = m.Groups[4].Value == "_REG_" ? Regular : m.Groups[4].Value;
        code = new SeatCode(cat, sc.Length == 0 ? null : sc, m.Groups[3].Value[0], group, m.Groups[5].Value[0]);
        return true;
    }

    public static SeatCode Parse(string text) =>
        TryParse(text, out var c) ? c : throw new FormatException($"Not a valid seat code: '{text}'");
}

public static class Categories
{
    /// <summary>Social categories in report order (SC split by internal reservation).</summary>
    public static readonly string[] ReportOrder = ["2A", "2B", "3A", "3B", "C1", "GM", "SC-A", "SC-B", "SC-C", "ST"];

    public static readonly string[] Groups = ["A", "B", "C", "D", "E"];

    /// <summary>Share of all seats reserved for each special group (50% special in total).</summary>
    public static readonly IReadOnlyDictionary<string, int> GroupTargetPercent = new Dictionary<string, int>
    {
        ["A"] = 5, ["B"] = 10, ["C"] = 15, ["D"] = 10, ["E"] = 10,
    };
}

public sealed record SubGroup(string Code, string Group, string English, string Kannada);

public sealed record SpecialGroup(string Code, string English, string Kannada, IReadOnlyList<SubGroup> SubGroups);

/// <summary>Special categories A–E and their sub-types, as listed in the 2026-27 special category report.</summary>
public static class SpecialGroups
{
    public static readonly IReadOnlyList<SpecialGroup> All =
    [
        new("A", "Children of sanitation workers, HIV-affected parents, and children with disabilities",
            "ಸಫಾಯಿ ಕರ್ಮಚಾರಿ, ಮ್ಯಾನ್ಯುಯಲ್ ಸ್ಕ್ಯಾವೆಂಜರ್, ಚಿಂದಿ ಆಯುವವರು, ಸ್ಮಶಾನ ಕಾರ್ಮಿಕರ ಮಕ್ಕಳು, ಅಂಗವಿಕಲ ಮಕ್ಕಳು, ಹೆಚ್.ಐ.ವಿ. ಪೀಡಿತ ಪೋಷಕರ ಮಕ್ಕಳು",
        [
            new("A1", "A", "Children of cemetery workers", "ಸ್ಮಶಾನ ಕಾರ್ಮಿಕರ ಮಕ್ಕಳು"),
            new("A2", "A", "Children of HIV-infected parents", "ಹೆಚ್.ಐ.ವಿ.ಗೆ ತುತ್ತಾದ ಪೋಷಕರ ಮಕ್ಕಳು"),
            new("A3", "A", "Children of identified manual scavengers", "ಗುರುತಿಸಿರುವ ಮ್ಯಾನ್ಯುಯಲ್ ಸ್ಕ್ಯಾವೆಂಜರ್ ಮಕ್ಕಳು"),
            new("A4", "A", "Children of rag pickers", "ಚಿಂದಿ ಆಯುವವರ ಮಕ್ಕಳು"),
            new("A5", "A", "Children of safai karmacharis", "ಸಫಾಯಿ ಕರ್ಮಚಾರಿಗಳ ಮಕ್ಕಳು"),
            new("A6", "A", "Children with more than 25% disability", "25% ಕ್ಕಿಂತ ಹೆಚ್ಚಿನ ಅಂಗವಿಕಲತೆ ಹೊಂದಿರುವ ಮಕ್ಕಳು"),
        ]),
        new("B", "Child labourers, bonded labourers, ex-devadasis, shepherds, soldiers, displaced families",
            "ಬಾಲ ಕಾರ್ಮಿಕರು, ಜೀತ ವಿಮುಕ್ತರು, ಮಾಜಿ ದೇವದಾಸಿಯರು, ಕುರಿಗಾಹಿಗಳು, ಸೈನಿಕರು, ಸ್ಥಳಾಂತರಗೊಂಡ ಕುಟುಂಬಗಳ ಮಕ್ಕಳು",
        [
            new("B1", "B", "Child labourers", "ಬಾಲ ಕಾರ್ಮಿಕರು"),
            new("B2", "B", "Children of freed bonded labourers", "ಜೀತ ವಿಮುಕ್ತ ಕಾರ್ಮಿಕರ ಮಕ್ಕಳು"),
            new("B3", "B", "Children of identified ex-devadasis", "ಗುರುತಿಸಿರುವ ಮಾಜಿ ದೇವದಾಸಿಯರ ಮಕ್ಕಳು"),
            new("B4", "B", "Children of nomadic shepherds", "ಸಂಚಾರಿ ಕುರಿಗಾಹಿಗಳ ಮಕ್ಕಳು"),
            new("B5", "B", "Children of project-displaced parents", "ಸರ್ಕಾರಿ ಯೋಜನೆಗಳಿಂದ ಸ್ಥಳಾಂತರಗೊಂಡ ಪೋಷಕರ ಮಕ್ಕಳು"),
            new("B6", "B", "Children of soldiers and ex-servicemen", "ಸೈನಿಕರು ಮತ್ತು ಮಾಜಿ ಸೈನಿಕರ ಮಕ್ಕಳು"),
        ]),
        new("C", "Single-parent and orphan children", "ಒಬ್ಬ ಪೋಷಕರನ್ನು ಮಾತ್ರ ಹೊಂದಿರುವ ಅಥವಾ ಅನಾಥ ಮಕ್ಕಳು",
        [
            new("C1", "C", "Children of a single parent", "ಏಕ ಪೋಷಕರ ಮಕ್ಕಳು"),
            new("C2", "C", "Orphans", "ಅನಾಥ ಮಕ್ಕಳು"),
            new("C3", "C", "Children of farmers who died by suicide", "ಆತ್ಮಹತ್ಯೆ ಮಾಡಿಕೊಂಡ ರೈತರ ಮಕ್ಕಳು"),
            new("C4", "C", "Children of widows", "ವಿಧವೆಯರ ಮಕ್ಕಳು"),
            new("C5", "C", "Children of divorced parents", "ವಿಚ್ಛೇದಿತ ಪೋಷಕರ ಮಕ್ಕಳು"),
            new("C6", "C", "Children whose parents died of COVID-19", "ಕೋವಿಡ್-19 ನಿಂದ ಮೃತಪಟ್ಟ ಪೋಷಕರ ಮಕ್ಕಳು"),
        ]),
        new("D", "Identified nomadic and semi-nomadic communities", "ಗುರುತಿಸಿರುವ ಅಲೆಮಾರಿ ಅರೆ-ಅಲೆಮಾರಿ ಸಮುದಾಯದ ಮಕ್ಕಳು",
        [
            new("D1", "D", "Nomadic and semi-nomadic children", "ಅಲೆಮಾರಿ ಮತ್ತು ಅರೆ-ಅಲೆಮಾರಿ ಮಕ್ಕಳು"),
        ]),
        new("E", "Passed 5th standard in SC/ST/OBC ashram schools", "ಆಶ್ರಮ ವಸತಿ ಶಾಲೆಗಳಲ್ಲಿ 5ನೇ ತರಗತಿಯಲ್ಲಿ ಉತ್ತೀರ್ಣರಾದ ಮಕ್ಕಳು",
        [
            new("E1", "E", "Passed 5th standard in an ashram residential school", "ಆಶ್ರಮ ವಸತಿ ಶಾಲೆಯಲ್ಲಿ 5ನೇ ತರಗತಿ ಉತ್ತೀರ್ಣ"),
        ]),
    ];

    public static SpecialGroup? Find(string group) => All.FirstOrDefault(g => g.Code == group);

    public static SubGroup? FindSub(string? code) =>
        code is null ? null : All.SelectMany(g => g.SubGroups).FirstOrDefault(s => s.Code == code.Trim().ToUpperInvariant());
}

/// <summary>KREIS divisions and their districts (from the special seat analysis workbook).</summary>
public static class Divisions
{
    public static readonly IReadOnlyDictionary<string, string> DistrictToDivision = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["BAGALKOTE"] = "Belagavi", ["BELAGAVI"] = "Belagavi", ["DHARWAD"] = "Belagavi", ["GADAG"] = "Belagavi",
        ["HAVERI"] = "Belagavi", ["UTTARA KANNADA"] = "Belagavi", ["VIJAYAPURA"] = "Belagavi",
        ["BENGALURU RURAL"] = "Bengaluru", ["BENGALURU URBAN"] = "Bengaluru", ["CHIKKABALLAPURA"] = "Bengaluru",
        ["CHITRADURGA"] = "Bengaluru", ["DAVANAGERE"] = "Bengaluru", ["KOLAR"] = "Bengaluru",
        ["RAMANAGARA"] = "Bengaluru", ["SHIVAMOGGA"] = "Bengaluru", ["TUMAKURU"] = "Bengaluru",
        ["BALLARI"] = "Kalaburagi", ["BIDAR"] = "Kalaburagi", ["KALABURAGI"] = "Kalaburagi", ["KOPPAL"] = "Kalaburagi",
        ["RAICHUR"] = "Kalaburagi", ["VIJAYANAGARA"] = "Kalaburagi", ["YADGIRI"] = "Kalaburagi",
        ["CHAMARAJANAGARA"] = "Mysuru", ["CHIKKAMAGALURU"] = "Mysuru", ["DAKSHINA KANNADA"] = "Mysuru",
        ["HASSAN"] = "Mysuru", ["KODAGU"] = "Mysuru", ["MANDYA"] = "Mysuru", ["MYSURU"] = "Mysuru", ["UDUPI"] = "Mysuru",
    };

    public static readonly string[] Names = ["Belagavi", "Bengaluru", "Kalaburagi", "Mysuru"];

    /// <summary>
    /// Neighbouring districts in the same division, nearest first. Used by the division round to offer the nearest
    /// vacant special seat. Drawn from the map and confirmed by KREIS on 24-12-2026; districts not listed follow in alphabetical order.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string[]> Neighbours = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
    {
        ["BAGALKOTE"] = ["VIJAYAPURA", "BELAGAVI", "GADAG"],
        ["BELAGAVI"] = ["BAGALKOTE", "VIJAYAPURA", "DHARWAD", "UTTARA KANNADA"],
        ["DHARWAD"] = ["GADAG", "HAVERI", "BELAGAVI", "UTTARA KANNADA"],
        ["GADAG"] = ["DHARWAD", "HAVERI", "BAGALKOTE"],
        ["HAVERI"] = ["DHARWAD", "GADAG", "UTTARA KANNADA"],
        ["UTTARA KANNADA"] = ["BELAGAVI", "DHARWAD", "HAVERI"],
        ["VIJAYAPURA"] = ["BAGALKOTE", "BELAGAVI"],
        ["BENGALURU URBAN"] = ["BENGALURU RURAL", "RAMANAGARA"],
        ["BENGALURU RURAL"] = ["BENGALURU URBAN", "RAMANAGARA", "TUMAKURU", "CHIKKABALLAPURA", "KOLAR"],
        ["CHIKKABALLAPURA"] = ["KOLAR", "BENGALURU RURAL", "TUMAKURU"],
        ["CHITRADURGA"] = ["DAVANAGERE", "TUMAKURU"],
        ["DAVANAGERE"] = ["CHITRADURGA", "SHIVAMOGGA"],
        ["KOLAR"] = ["CHIKKABALLAPURA", "BENGALURU RURAL"],
        ["RAMANAGARA"] = ["BENGALURU URBAN", "BENGALURU RURAL", "TUMAKURU"],
        ["SHIVAMOGGA"] = ["DAVANAGERE"],
        ["TUMAKURU"] = ["BENGALURU RURAL", "RAMANAGARA", "CHIKKABALLAPURA", "CHITRADURGA"],
        ["BALLARI"] = ["VIJAYANAGARA", "KOPPAL", "RAICHUR"],
        ["BIDAR"] = ["KALABURAGI"],
        ["KALABURAGI"] = ["BIDAR", "YADGIRI"],
        ["KOPPAL"] = ["RAICHUR", "BALLARI", "VIJAYANAGARA"],
        ["RAICHUR"] = ["YADGIRI", "KOPPAL", "BALLARI"],
        ["VIJAYANAGARA"] = ["BALLARI", "KOPPAL"],
        ["YADGIRI"] = ["KALABURAGI", "RAICHUR"],
        ["CHAMARAJANAGARA"] = ["MYSURU"],
        ["CHIKKAMAGALURU"] = ["HASSAN", "UDUPI", "DAKSHINA KANNADA"],
        ["DAKSHINA KANNADA"] = ["UDUPI", "KODAGU", "HASSAN", "CHIKKAMAGALURU"],
        ["HASSAN"] = ["CHIKKAMAGALURU", "KODAGU", "MANDYA", "MYSURU", "DAKSHINA KANNADA"],
        ["KODAGU"] = ["MYSURU", "HASSAN", "DAKSHINA KANNADA"],
        ["MANDYA"] = ["MYSURU", "HASSAN", "CHAMARAJANAGARA"],
        ["MYSURU"] = ["MANDYA", "CHAMARAJANAGARA", "KODAGU", "HASSAN"],
        ["UDUPI"] = ["DAKSHINA KANNADA", "CHIKKAMAGALURU"],
    };

    /// <summary>The other districts of <paramref name="district"/>'s division, nearest first.</summary>
    public static IReadOnlyList<string> OthersNearestFirst(string district)
    {
        if (!DistrictToDivision.TryGetValue(district, out var division)) return [];
        var near = Neighbours.GetValueOrDefault(district) ?? [];
        var rest = DistrictToDivision.Where(d => d.Value == division && !Same(d.Key, district) && !near.Contains(d.Key, StringComparer.OrdinalIgnoreCase))
            .Select(d => d.Key).Order(StringComparer.OrdinalIgnoreCase);
        return near.Concat(rest).ToList();
    }

    public static string? Find(string? name) =>
        Names.FirstOrDefault(n => string.Equals(n, name?.Trim(), StringComparison.OrdinalIgnoreCase));

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Reports sometimes spell district names differently.</summary>
    public static string NormaliseDistrict(string name)
    {
        var n = Regex.Replace(name.Trim().ToUpperInvariant(), @"\s+", " ");
        return n switch
        {
            "YADAGIRI" => "YADGIRI",
            "CHIKMAGALUR" or "CHIKKAMAGALUR" => "CHIKKAMAGALURU",
            "BANGALORE RURAL" => "BENGALURU RURAL",
            "BANGALORE URBAN" => "BENGALURU URBAN",
            _ => n,
        };
    }
}
