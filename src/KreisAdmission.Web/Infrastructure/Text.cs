using System.Globalization;
using System.Text.Json;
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

    /// <summary>Text with {0}-style placeholders.</summary>
    public string F(string english, params object?[] args) => string.Format(CultureInfo.CurrentCulture, this[english], args);

    public string Status(AllotmentStatus s) => this[s switch
    {
        AllotmentStatus.Allotted => "Waiting",
        AllotmentStatus.Admitted => "Admitted",
        AllotmentStatus.NotReported => "Did not report",
        AllotmentStatus.Declined => "Declined",
        AllotmentStatus.Left => "Left the school",
        _ => s.ToString(),
    }];

    public string Group(string g) => g == SeatCode.Regular ? this["Regular"] : F("Special {0}", g);

    public string GroupName(string g) =>
        SpecialGroups.Find(g) is { } sg ? (IsKannada ? sg.Kannada : sg.English) : this["Regular"];

    public string SubGroupName(string? code) =>
        SpecialGroups.FindSub(code) is { } s ? $"{s.Code}: {(IsKannada ? s.Kannada : s.English)}" : "";

    public string Gender(char g) => g == 'F' ? this["Girl"] : this["Boy"];
    public string Locality(char l) => l == 'L' ? this["Local"] : this["Non-local"];
}
