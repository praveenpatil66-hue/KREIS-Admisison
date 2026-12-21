using KreisAdmission.Core.Allotting;
using KreisAdmission.Core.Data;
using KreisAdmission.Core.Domain;
using KreisAdmission.Core.Services;
using KreisAdmission.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KreisAdmission.Web.Pages.Dashboard;

/// <summary>
/// GO 12-11-2021 para 10: after a round, a regular seat nobody of its own kind is waiting for is re-tagged for the
/// other gender of the same category, then the next category. Head office (any district or all) and district
/// officers (own district, after hand-over) preview the changes, then confirm.
/// </summary>
public class FillEmptyModel(AdmissionDb db, YearSetting years, CurrentUser me, GoConversion go, Text t) : AppPage
{
    public string Year { get; private set; } = "";
    [BindProperty(SupportsGet = true)] public string? District { get; set; }
    public bool IsHeadOffice { get; private set; }
    public List<string> Districts { get; private set; } = [];
    public string OrderText { get; private set; } = "";
    public ConversionPreview? Preview { get; private set; }

    private async Task<AreaScope> LoadAsync()
    {
        var who = await me.ScopeAsync();
        Year = await years.GetAsync();
        IsHeadOffice = who.IsHeadOffice;
        if (who.Role == Roles.District) District = who.District;
        else if (IsHeadOffice) Districts = await db.Schools.Select(s => s.District).Distinct().OrderBy(d => d).ToListAsync();
        if (string.IsNullOrWhiteSpace(District)) District = null;
        OrderText = await go.OrderTextAsync();
        return who;
    }

    public async Task OnGetAsync() => await LoadAsync();

    public async Task<IActionResult> OnPostPreviewAsync()
    {
        var who = await LoadAsync();
        try { Preview = await go.PreviewAsync(Year, District, who); }
        catch (AdmissionRuleException ex) { ProblemNow(t.Rule(ex)); }
        return Page();
    }

    public async Task<IActionResult> OnPostConfirmAsync(string? fingerprint)
    {
        var who = await LoadAsync();
        try
        {
            var n = await go.ConfirmAsync(Year, District, fingerprint ?? "", who);
            Notice(t.F("{0} seats re-tagged as the GO says. Run the next round to fill them.", n));
            return RedirectToPage(new { district = District });
        }
        catch (AdmissionRuleException ex) { ProblemNow(t.Rule(ex)); return Page(); }
    }
}
