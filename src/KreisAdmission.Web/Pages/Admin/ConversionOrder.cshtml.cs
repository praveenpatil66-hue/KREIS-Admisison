using KreisAdmission.Core.Allotting;
using KreisAdmission.Core.Services;
using KreisAdmission.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace KreisAdmission.Web.Pages.Admin;

/// <summary>The order in which an empty regular seat passes from one category to the next (GO 12-11-2021 para 10).</summary>
public class ConversionOrderModel(CurrentUser me, GoConversion go, Text t) : AppPage
{
    [BindProperty] public string Order { get; set; } = "";
    public string Default => ConversionOrder.Default;

    public async Task OnGetAsync() => Order = await go.OrderTextAsync();

    public async Task<IActionResult> OnPostAsync(bool reset)
    {
        try
        {
            await go.SaveOrderAsync(reset ? ConversionOrder.Default : Order, await me.ScopeAsync());
            Notice(t["Order saved."]);
            return RedirectToPage();
        }
        catch (AdmissionRuleException ex) { ProblemNow(t.Rule(ex)); return Page(); }
    }
}
