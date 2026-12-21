namespace KreisAdmission.Web.Infrastructure;

/// <summary>
/// Karnataka's districts as tiles placed roughly where they are on the map (north at the top), for the dashboards.
/// Not to scale: each district is one tile, so small and large districts are equally easy to read.
/// </summary>
public static class KarnatakaMap
{
    public const int Columns = 6;
    public const int Rows = 10;

    public sealed record Place(string District, int Row, int Column, string Kannada);

    public static readonly IReadOnlyList<Place> Places =
    [
        new("BIDAR", 0, 3, "ಬೀದರ್"),
        new("VIJAYAPURA", 1, 1, "ವಿಜಯಪುರ"),
        new("KALABURAGI", 1, 2, "ಕಲಬುರಗಿ"),
        new("BELAGAVI", 2, 0, "ಬೆಳಗಾವಿ"),
        new("BAGALKOTE", 2, 1, "ಬಾಗಲಕೋಟೆ"),
        new("YADGIRI", 2, 2, "ಯಾದಗಿರಿ"),
        new("RAICHUR", 2, 3, "ರಾಯಚೂರು"),
        new("DHARWAD", 3, 1, "ಧಾರವಾಡ"),
        new("GADAG", 3, 2, "ಗದಗ"),
        new("KOPPAL", 3, 3, "ಕೊಪ್ಪಳ"),
        new("UTTARA KANNADA", 4, 0, "ಉತ್ತರ ಕನ್ನಡ"),
        new("HAVERI", 4, 1, "ಹಾವೇರಿ"),
        new("VIJAYANAGARA", 4, 2, "ವಿಜಯನಗರ"),
        new("BALLARI", 4, 3, "ಬಳ್ಳಾರಿ"),
        new("UDUPI", 5, 0, "ಉಡುಪಿ"),
        new("SHIVAMOGGA", 5, 1, "ಶಿವಮೊಗ್ಗ"),
        new("DAVANAGERE", 5, 2, "ದಾವಣಗೆರೆ"),
        new("CHITRADURGA", 5, 3, "ಚಿತ್ರದುರ್ಗ"),
        new("DAKSHINA KANNADA", 6, 0, "ದಕ್ಷಿಣ ಕನ್ನಡ"),
        new("CHIKKAMAGALURU", 6, 1, "ಚಿಕ್ಕಮಗಳೂರು"),
        new("TUMAKURU", 6, 3, "ತುಮಕೂರು"),
        new("CHIKKABALLAPURA", 6, 4, "ಚಿಕ್ಕಬಳ್ಳಾಪುರ"),
        new("KODAGU", 7, 0, "ಕೊಡಗು"),
        new("HASSAN", 7, 1, "ಹಾಸನ"),
        new("MANDYA", 7, 2, "ಮಂಡ್ಯ"),
        new("BENGALURU RURAL", 7, 3, "ಬೆಂಗಳೂರು ಗ್ರಾಮಾಂತರ"),
        new("BENGALURU URBAN", 7, 4, "ಬೆಂಗಳೂರು ನಗರ"),
        new("KOLAR", 7, 5, "ಕೋಲಾರ"),
        new("MYSURU", 8, 1, "ಮೈಸೂರು"),
        new("RAMANAGARA", 8, 3, "ರಾಮನಗರ"),
        new("CHAMARAJANAGARA", 9, 2, "ಚಾಮರಾಜನಗರ"),
    ];

    private static readonly Dictionary<string, Place> ByName = Places.ToDictionary(p => p.District, StringComparer.OrdinalIgnoreCase);

    /// <summary>The district's name for the screen: in Kannada, or in English written as "Uttara Kannada".</summary>
    public static string Name(string district, bool kannada) =>
        kannada && ByName.TryGetValue(district, out var p) ? p.Kannada : TitleCase(district);

    /// <summary>For a narrow tile: the name with soft hyphens where a long one-word name may break.</summary>
    public static string TileName(string district, bool kannada)
    {
        var name = Name(district, kannada);
        if (kannada) return name;
        foreach (var (whole, broken) in Breaks) if (name == whole) return broken;
        return name;
    }

    private static readonly (string, string)[] Breaks =
    [
        ("Chikkamagaluru", "Chikka\u00ADmagaluru"), ("Chikkaballapura", "Chikka\u00ADballapura"),
        ("Chamarajanagara", "Chamaraja\u00ADnagara"), ("Vijayanagara", "Vijaya\u00ADnagara"), ("Vijayapura", "Vijaya\u00ADpura"),
        ("Kalaburagi", "Kala\u00ADburagi"), ("Ramanagara", "Rama\u00ADnagara"), ("Shivamogga", "Shiva\u00ADmogga"),
        ("Chitradurga", "Chitra\u00ADdurga"), ("Davanagere", "Davana\u00ADgere"),
    ];

    private static readonly Dictionary<string, string> DivisionKannada = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Belagavi"] = "ಬೆಳಗಾವಿ", ["Bengaluru"] = "ಬೆಂಗಳೂರು", ["Kalaburagi"] = "ಕಲಬುರಗಿ", ["Mysuru"] = "ಮೈಸೂರು",
    };

    public static string DivisionName(string division, bool kannada) =>
        kannada && DivisionKannada.TryGetValue(division, out var k) ? k : TitleCase(division);

    /// <summary>A division or a district, whichever the name is, for the screen.</summary>
    public static string PlaceName(string place, bool kannada) =>
        DivisionKannada.ContainsKey(place.Trim()) ? DivisionName(place.Trim(), kannada) : Name(place.Trim(), kannada);

    public static string TitleCase(string s) =>
        System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(s.Trim().ToLowerInvariant());

    /// <summary>A step from 0 to 5 for the tile's shade: the share of seats with an admitted student.</summary>
    public static int Shade(double fillPercent) => fillPercent switch
    {
        <= 0 => 0,
        < 20 => 1,
        < 40 => 2,
        < 60 => 3,
        < 80 => 4,
        _ => 5,
    };
}
