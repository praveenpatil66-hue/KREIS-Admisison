using System.Text;
using KreisAdmission.Core.Domain;
using KreisAdmission.Core.Services;
using KreisAdmission.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreisAdmission.Web.Pages.Reports;

/// <summary>The special category (A–E) report, in the same shape as the head office's district-wise report.</summary>
public class SpecialModel(CurrentUser me, YearSetting years, KreisAdmission.Core.Services.Reports reports) : AppPage
{
    [BindProperty(SupportsGet = true)] public string? Group { get; set; }
    public string Year { get; private set; } = "";
    public List<GroupReportRow> Rows { get; private set; } = [];
    public int TotalSeats { get; private set; }

    public async Task OnGetAsync()
    {
        var scope = await me.ScopeAsync();
        Year = await years.GetAsync();
        var facts = await reports.FactsAsync(Year, scope);
        TotalSeats = facts.Count;
        Rows = KreisAdmission.Core.Services.Reports.SpecialGroupReport(facts);
        if (Group is not null && Categories.Groups.Contains(Group)) Rows = Rows.Where(r => r.Group == Group).ToList();
        else Group = null;
    }

    public IEnumerable<string> GroupsShown => Group is null ? Categories.Groups : [Group];

    public async Task<IActionResult> OnGetCsvAsync()
    {
        await OnGetAsync();
        var subs = SpecialGroups.All.Where(g => GroupsShown.Contains(g.Code)).SelectMany(g => g.SubGroups).ToList();
        var sb = new StringBuilder();
        sb.AppendLine("Division,District,Group,Seats,Allotted or admitted,Admitted,Converted to regular,Filled %," + string.Join(",", subs.Select(s => $"Admitted {s.Code} {s.English}")));
        foreach (var r in Rows)
            sb.AppendLine($"{r.Division},{r.District},{r.Group},{r.Seats},{r.Allotted},{r.Admitted},{r.Converted},{Pct(r.Admitted, r.Seats)}," +
                          string.Join(",", subs.Select(s => r.AdmittedBySubGroup.GetValueOrDefault(s.Code))));
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv",
            $"special-categories-{Year}{(Group is null ? "" : "-" + Group)}.csv");
    }

    public static string Pct(int a, int b) => b == 0 ? "–" : (100.0 * a / b).ToString("0.0");
}
