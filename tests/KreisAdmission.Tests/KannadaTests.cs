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

    sealed class Env(string root) : Microsoft.AspNetCore.Hosting.IWebHostEnvironment
    {
        public string WebRootPath { get; set; } = root;
        public Microsoft.Extensions.FileProviders.IFileProvider WebRootFileProvider { get; set; } = null!;
        public string ApplicationName { get; set; } = "t";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
        public string ContentRootPath { get; set; } = root;
        public string EnvironmentName { get; set; } = "Test";
    }

    [Fact]
    public void Round_names_the_website_makes_are_shown_in_Kannada_and_typed_names_as_typed()
    {
        var t = new KreisAdmission.Web.Infrastructure.Text(new Env(Path.Combine(Root(), "src", "KreisAdmission.Web")));
        var before = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            System.Globalization.CultureInfo.CurrentUICulture = new System.Globalization.CultureInfo("kn-IN");
            Assert.Equal("ರಾಜ್ಯ ಸುತ್ತು 2", t.Round("State round 2"));
            Assert.Equal("ಗದಗ ಜಿಲ್ಲಾ ಸುತ್ತು 1", t.Round("Gadag district round 1"));
            Assert.Equal("ಬೆಳಗಾವಿ ವಿಭಾಗ ಸುತ್ತು 1 (ವಿಶೇಷ ಸೀಟುಗಳು)", t.Round("Belagavi division round 1 (special seats)"));
            Assert.Equal("ಸಿಬ್ಬಂದಿ ಮಕ್ಕಳು (ವಿನಾಯಿತಿ)", t.Round("Staff children (exception)"));
            Assert.Equal("ಸುತ್ತು 9", t.Round("Round 9"));
            Assert.Equal("Special drive March", t.Round("Special drive March"));
            System.Globalization.CultureInfo.CurrentUICulture = new System.Globalization.CultureInfo("en-IN");
            Assert.Equal("State round 2", t.Round("State round 2"));
        }
        finally { System.Globalization.CultureInfo.CurrentUICulture = before; }
    }
}
