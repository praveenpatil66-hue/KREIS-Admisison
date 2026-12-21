using KreisAdmission.Core.Data;
using KreisAdmission.Core.Domain;
using KreisAdmission.Core.Services;
using KreisAdmission.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KreisAdmission.Web.Pages.Dashboard;

/// <summary>Cases an officer should look at in their area, grouped by kind.</summary>
public class ExceptionsModel(CurrentUser me, YearSetting years, AdmissionProgress progress) : AppPage
{
    [BindProperty(SupportsGet = true)] public string? Division { get; set; }
    [BindProperty(SupportsGet = true)] public string? District { get; set; }
    public AreaScope Scope { get; private set; } = null!;
    public List<ExceptionItem> Items { get; private set; } = [];

    /// <summary>The kinds in the order shown, with their heading and what an officer should do.</summary>
    public static readonly (string Kind, string Title, string Help)[] Groups =
    [
        (AdmissionProgress.LongWait, "Waiting 5 days or more, no reason from the school", "Call the school: the student has not been admitted and the school has not said why."),
        (AdmissionProgress.NotJoined, "Marked 'did not report' or 'declined'", "Read the school's note. If it is thin, call the parent before the seat goes to the next round."),
        (AdmissionProgress.HeadOfficeCode, "Admission codes issued by head office", "The parent's OTP did not work, so head office gave the school a one-time code. The reason is shown."),
        (AdmissionProgress.AdmittedByHeadOffice, "Admitted by head office without the parent's OTP", "Head office recorded the admission itself."),
        (AdmissionProgress.Reset, "Status put back to 'waiting' by head office", "A recorded status was corrected."),
    ];

    public async Task OnGetAsync()
    {
        Scope = await me.ScopeAsync();
        if (Scope.Role == Roles.Division) Division = Scope.Division;
        if (Scope.Role == Roles.District) { District = Scope.District; Division = null; }
        Items = await progress.ExceptionsAsync(await years.GetAsync(), Scope, District, Division);
    }

    public string AreaLabel(Text t) => District is not null ? t.F("{0} district", KarnatakaMap.Name(District, Text.IsKannada))
        : Division is not null ? t.F("{0} division", KarnatakaMap.DivisionName(Division, Text.IsKannada)) : t["Karnataka"];
}
