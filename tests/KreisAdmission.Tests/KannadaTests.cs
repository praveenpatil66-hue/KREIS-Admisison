using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using KreisAdmission.Core.Services;

namespace KreisAdmission.Tests;

/// <summary>Schools open the site in Kannada, so every admission rule message needs a Kannada version.</summary>
public sealed class KannadaTests
{
    static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "KreisAdmission.sln"))) d = d.Parent;
        return d?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }

    static Dictionary<string, string> Kannada() => JsonSerializer.Deserialize<Dictionary<string, string>>(
        File.ReadAllText(Path.Combine(Root(), "src", "KreisAdmission.Web", "Resources", "kn.json")))!;

    [Fact]
    public void Every_screen_text_has_Kannada()
    {
        var kn = Kannada();
        var web = Path.Combine(Root(), "src", "KreisAdmission.Web");
        var missing = new List<string>();
        var found = 0;
        foreach (var file in Directory.EnumerateFiles(Path.Combine(web, "Pages"), "*.cs*", SearchOption.AllDirectories)
                     .Concat(Directory.EnumerateFiles(Path.Combine(web, "Infrastructure"), "*.cs")))
            foreach (Match m in Regex.Matches(File.ReadAllText(file), "\\b[Tt](?:\\[|\\.F\\()\\s*\"((?:[^\"\\\\]|\\\\.)+)\""))
            {
                found++;
                var key = m.Groups[1].Value.Replace("\\\"", "\"");
                if (!kn.ContainsKey(key)) missing.Add($"{Path.GetFileName(file)}: {key}");
            }
        Assert.True(found >= 300, $"Only {found} texts found; the search in this test needs fixing.");
        Assert.True(missing.Count == 0, "No Kannada for:\n" + string.Join("\n", missing.Distinct()));
    }

    [Fact]
    public void Every_admission_rule_message_has_Kannada()
    {
        var kn = Kannada();
        var missing = new List<string>();
        var found = 0;
        foreach (var file in new[] { "Services/AdmissionService.cs", "Services/StudentFiles.cs", "Allotting/AllotmentRunner.cs", "Allotting/GoConversion.cs", "Allotting/ExtraSeats.cs" })
        {
            var src = File.ReadAllText(Path.Combine(Root(), "src", "KreisAdmission.Core", file));
            Assert.DoesNotContain("AdmissionRuleException($", src); // values go in {0} places, so they can be translated
            foreach (Match m in Regex.Matches(src, @"(?:new AdmissionRuleException|(?<!string )\bRequired)\("))
            {
                var call = src[m.Index..src.IndexOf(';', m.Index)];
                foreach (Match lit in Regex.Matches(call, "(?<!\\$)\"((?:[^\"\\\\]|\\\\.)+)\""))
                {
                    found++;
                    if (!kn.ContainsKey(lit.Groups[1].Value)) missing.Add(lit.Groups[1].Value);
                }
            }
        }
        Assert.True(found >= 60, $"Only {found} messages found; the search in this test needs fixing.");
        Assert.True(missing.Count == 0, "No Kannada for:\n" + string.Join("\n", missing.Distinct()));
    }

    [Fact]
    public void Rule_message_keeps_its_values_in_Kannada()
    {
        var ex = new AdmissionRuleException("SATS ID {0} is already used for a student admitted in school {1}.", "123456789", 268);
        Assert.Equal("SATS ID 123456789 is already used for a student admitted in school 268.", ex.Message);
        var kn = Kannada()[ex.Template];
        var shown = string.Format(CultureInfo.InvariantCulture, kn, ex.Args);
        Assert.Contains("123456789", shown);
        Assert.Contains("268", shown);
        Assert.DoesNotContain("{", shown);
    }
}
